using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TrustForge.Api;

// Single-host installation. Only fixed names signal the privileged worker.
// The web process has no write access to CA material, offline keys or signed packages.
internal static class CaLifecycle
{
#if CA_TEST
    const string Base = "./";
    const string FileName = "./ca-devices.json";
#else
    const string Base = "/var/lib/trustforge-ca/";
    const string FileName = "/var/lib/trustforge/ca/devices.json";
#endif
    static readonly object Gate = new();
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal sealed record AgentReport(string Status, string Fingerprint, long Sequence);
    internal sealed record Command(string Action, string Value);
    internal sealed record FirstPinRequest(string Pem,string Fingerprint,string Root,string Proof);
    const string PinQueue=Base+"queue/first-pin.json";
    internal sealed record NetworkReport(string OS, string Mode, bool Primary, bool Secondary, bool System, bool HTTPS, string Ticket, string VPN="",bool HasBackup=true,long Revision=0,string Adapter="",string Prefix="");
    sealed record Device(string Name, string Key, string Status="new", string Fingerprint="", long Sequence=0, long Seen=0,
        NetworkReport? Network=null, long Heartbeat=0, string Pending="", long Requested=0,
        NetworkReport? Diagnostic=null, long Tested=0,string User="",string Subject="");
    sealed record Vote(string Subject, string User, string Proposal, long At, bool Complete);
    internal sealed record Join(string Name,string Key,string Invite);
    sealed record Applicant(string Name,string Key,long At,string User,string Subject="");
    sealed record Invitation(string Subject,string User,string Hash,long Until);
    internal sealed record SplitDns(string Domain,string PortalIP,string Primary,string Secondary="",string CIDR="auto",bool OpenVPNNative=true,string Interface="auto",
        string Mode="",string SangforInterface="",string SangforCIDR="",string HuaweiInterface="",string HuaweiCIDR="");
    sealed class Registry
    {
        public long Revision {get;set;}
        public SplitDns? Policy {get;set;}
        public List<Invitation> Invitations {get;set;}=[];
        public List<Applicant> Waiting {get;set;}=[];
        public List<Device> Devices {get;set;} = [];
        public List<Vote> History {get;set;} = [];
    }

    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    internal static IResult Download(string name)
    {
        if(name=="TrustForge-Setup.exe"){
            const string file="/var/www/trustforge-ca/TrustForge-Setup.exe";
            if(!File.Exists(Base+"status.json") || !File.Exists(file))return Results.NotFound();
            var state=State();
            if(!state.TryGetProperty("onboarding",out var package) ||
               Now-state.GetProperty("updated").GetInt64()>180 ||
               new FileInfo(file).Length>64*1024*1024)return Results.Conflict();
            var payload=File.ReadAllBytes(file);
            if(Hash(payload)!=package.GetProperty("sha256").GetString())return Results.Conflict();
            return Results.File(payload,"application/octet-stream",name);
        }
        string? path=name switch
        {
            "signing.pem" or "update.json" or "request.json" => Base+name,
            "rotate.py" or "TrustForgeEndpoint.msi" or "trustforge-agent" or "trustforge-agent.exe" or "install-windows.ps1" or "install-linux.sh" =>
                "/opt/trustforge/deploy/ca/"+name,
            _ => null
        };
        if(path is null || !File.Exists(path)) return Results.NotFound();
        return Results.File(path,"application/octet-stream",name);
    }
    static string Hash(byte[] value) => Convert.ToHexStringLower(SHA256.HashData(value));
    static Registry Load() => File.Exists(FileName)
        ? JsonSerializer.Deserialize<Registry>(File.ReadAllBytes(FileName),Json) ?? throw new InvalidDataException()
        : new();
    static void Save(Registry data)
    {
        string tmp=FileName+"."+Guid.NewGuid().ToString("N");
        File.WriteAllBytes(tmp,JsonSerializer.SerializeToUtf8Bytes(data,Json));
        File.Move(tmp,FileName,true);
    }

    internal static void MovePolicy(string oldIp,string newIp)
    {
        lock(Gate){
            var data=Load();
            if(data.Policy is not {} p)return;
            var next=p with {PortalIP=p.PortalIP==oldIp?newIp:p.PortalIP,
                Primary=p.Primary==oldIp?newIp:p.Primary,Secondary=p.Secondary==oldIp?newIp:p.Secondary};
            if(next==p)return;
            if(next.Primary==next.Secondary)throw new InvalidOperationException();
            data.Policy=next;
            data.Revision++;
            Save(data);
        }
    }

    static JsonElement State() => JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Base+"status.json"));
    static bool Ready(Device device, JsonElement state) =>
        device.Status=="installed" && device.Sequence==state.GetProperty("counter").GetInt64()
        && device.Fingerprint==state.GetProperty("candidate").GetString()
        && device.Seen>=state.GetProperty("published").GetInt64() && Now-device.Seen<86400;
    static string Proposal(JsonElement state) => state.GetProperty("phase").GetString()+"-"+
        (state.TryGetProperty("digest",out var d)?d.GetString():"");

    internal static bool HasEnrollment(string subject)
    {
        lock(Gate)
        {
            var data=Load();
            return data.Devices.Any(d=>d.Subject==subject) ||
                data.Waiting.Any(d=>d.Subject==subject && Now-d.At<86400) ||
                data.Invitations.Any(i=>i.Until>Now && (i.Subject==subject || i.Subject=="pair:"+subject));
        }
    }

    internal static HashSet<string> ApprovedSubjects()
    {
        lock(Gate)
            return Load().Devices.Select(d=>d.Subject).Where(s=>!string.IsNullOrEmpty(s))
                .ToHashSet(StringComparer.Ordinal);
    }

    internal static IResult FirstPin(FirstPinRequest input,ClaimsPrincipal user,ILoggerFactory logs)
    {
        var actor=user.FindFirstValue("sub");
        if (!user.IsInRole("SuperAdmin") || string.IsNullOrEmpty(actor)) return Results.Forbid();
        if(input.Pem is not {Length: >= 400 and <= 2048} ||
           input.Proof is not {Length:64} || !input.Proof.All(char.IsAsciiHexDigit))
            return Results.BadRequest();
        var bytes=Encoding.UTF8.GetBytes(input.Pem);
        if(Hash(bytes)!=input.Fingerprint || !input.Pem.StartsWith("-----BEGIN PUBLIC KEY-----\n",StringComparison.Ordinal))
            return Results.BadRequest();
        try {
            using var key=RSA.Create();
            key.ImportFromPem(input.Pem);
            if(key.KeySize is <3072 or >8192 || input.Pem!=key.ExportSubjectPublicKeyInfoPem()+"\n")
                return Results.BadRequest();
        } catch(Exception e) when(e is ArgumentException or CryptographicException) {return Results.BadRequest();}
        lock(Gate) {
            var s=State();
            if(s.GetProperty("phase").GetString()!="idle" || s.GetProperty("counter").GetInt64()!=0 ||
               s.GetProperty("pin").GetString()!="" || s.GetProperty("current").GetString()!=input.Root ||
               !s.TryGetProperty("setupStatus",out var status) || status.GetString()!="unbound" ||
               (s.TryGetProperty("pinError",out var error) && error.GetString()=="protected") ||
               File.Exists(Base+"signing.pem") || File.Exists(PinQueue)) return Results.Conflict();
            var tmp=PinQueue+"."+Guid.NewGuid().ToString("N");
            try {
                using(var stream=File.Open(tmp,FileMode.CreateNew,FileAccess.Write))
                    JsonSerializer.Serialize(stream,new{pem=Convert.ToBase64String(bytes),proof=input.Proof});
                File.Move(tmp,PinQueue);
            } finally { File.Delete(tmp); }
            logs.CreateLogger("CaLifecycle").LogInformation("CA first pin queued by {Actor} fingerprint={Pin}",actor,input.Fingerprint);
            return Results.Ok(new{queued=true});
        }
    }

    internal static IResult Status()
    {
        lock(Gate)
        {
            if (!File.Exists(Base+"status.json")) return Results.Ok(new { available=false });
            var state=State();
            var data=Load();
            bool rollout=state.GetProperty("phase").GetString()=="activate";
            return Results.Ok(new { available=true, pinPending=File.Exists(PinQueue), state, data.Revision,data.Policy,waiting=data.Waiting.Where(x=>Now-x.At<86400).Select(x=>new{x.Name,x.User,id=Hash(Encoding.ASCII.GetBytes(x.Key)),x.At}).ToArray(), proposal=Proposal(state),
                devices=data.Devices.Select(d=>new {d.Name,d.User,d.Status,d.Fingerprint,d.Sequence,d.Seen,d.Network,d.Heartbeat,d.Diagnostic,d.Tested,pending=d.Pending!="" && Now-d.Requested<900,
                    id=Hash(Encoding.ASCII.GetBytes(d.Key)),ready=rollout && Ready(d,state)}).ToArray(),
                history=data.History.TakeLast(20).Reverse().ToArray() });
        }
    }

    internal static IResult Submit(Command input, ClaimsPrincipal user, ILoggerFactory logs, HttpResponse response)
    {
        var sub=user.FindFirstValue("sub");
        if (string.IsNullOrEmpty(sub)) return Results.Forbid();
        var actor=user.FindFirstValue("preferred_username")??sub;
        response.Headers.CacheControl="no-store";
        lock(Gate)
        {
            var state=State();
            var data=Load();
            var phase=state.GetProperty("phase").GetString();
            var proposal=Proposal(state);
            var log=logs.CreateLogger("CaLifecycle");
            if(input.Action is "accept" or "reject")
            {
                var pending=data.Waiting.FirstOrDefault(x=>Hash(Encoding.ASCII.GetBytes(x.Key))==input.Value);
                if(pending==null || Now-pending.At>=86400)return Results.Conflict();
                if(input.Action=="accept")
                {
                    if(File.Exists(Base+"queue/"+proposal)||data.Devices.Any(x=>x.Key==pending.Key||x.Name.Equals(pending.Name,StringComparison.OrdinalIgnoreCase)))
                        return Results.Conflict(new {error="已有同名设备或正在切换 CA"});
                    data.Devices.Add(new(pending.Name,pending.Key,User:pending.User,Subject:pending.Subject));
                }
                data.Waiting.Remove(pending);
                Save(data);
                log.LogInformation("Endpoint {Action} {Id} by {Subject}",input.Action,input.Value,sub);
                return Results.Ok(new {ok=true});
            }
            if(input.Action is "policy" or "withdraw")
            {
                SplitDns? policy=null;
                if(input.Action=="policy")
                {
                    if(input.Value is null || input.Value.Length>1024)return Results.BadRequest();
                    try {policy=JsonSerializer.Deserialize<SplitDns>(input.Value,Json);}
                    catch(JsonException){return Results.BadRequest();}
                    if(policy==null || !Valid(policy,response.HttpContext.Request.Host.Host))
                        return Results.BadRequest(new {error="请核对工作台域名、DNS 地址、接管模式和每组 VPN 网卡及地址池"});
                }
                data.Policy=policy;
                data.Revision++;
                Save(data);
                log.LogInformation("Endpoint policy {Revision} {Action} by {Subject}",data.Revision,input.Action,sub);
                return Results.Ok(new {data.Revision});
            }
            if(input.Action=="diagnose")
            {
                int index=data.Devices.FindIndex(d=>Hash(Encoding.ASCII.GetBytes(d.Key))==input.Value);
                if(index<0) return Results.NotFound();
                var device=data.Devices[index];
                if(device.Pending!="" && Now-device.Requested<900) return Results.Conflict(new {error="诊断已排队"});
                data.Devices[index]=device with { Pending=Guid.NewGuid().ToString("N"),Requested=Now };
                Save(data);
                log.LogInformation("Endpoint diagnostic requested by {Subject} for {Id}",sub,input.Value);
                return Results.Ok(new {queued=true});
            }
            bool queued=File.Exists(Base+"queue/"+proposal);

            if (input.Action=="enroll")
            {
                if (queued || string.IsNullOrWhiteSpace(input.Value) || input.Value.Length>80 ||
                    input.Value.Any(char.IsControl) || data.Devices.Any(d=>d.Name.Equals(input.Value,StringComparison.OrdinalIgnoreCase)))
                    return Results.Conflict(new {error="设备名无效、已存在或正在切换"});
                var token=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
                data.Devices.Add(new(input.Value,Hash(Encoding.ASCII.GetBytes(token))));
                Save(data);
                log.LogInformation("CA enrollment {Device} by {Subject}",input.Value,sub);
                return Results.Ok(new {token,pin=state.GetProperty("pin").GetString(),
                    minimum=state.TryGetProperty("distributed",out var seq)?seq.GetInt64():1L});
            }
            if (input.Action=="request" && phase=="idle")
            {
                using var request=File.Open(Base+"queue/request",FileMode.CreateNew,FileAccess.Write);
                log.LogInformation("CA request by {Subject}",sub);
                return Results.Ok(new { queued=true });
            }
            int retire=-1;
            if(input.Action=="retire" && !queued)
            {
                retire=data.Devices.FindIndex(d=>Hash(Encoding.ASCII.GetBytes(d.Key))==input.Value);
                if(retire<0) return Results.Conflict();
                proposal="retire-"+state.GetProperty("counter").GetInt64()+"-"+input.Value;
            }
            else if (input.Action!="approve" || phase is not ("activate" or "publish") || queued ||
                proposal!=input.Value || !System.Text.RegularExpressions.Regex.IsMatch(proposal,@"^(activate|publish)-[0-9a-f]{64}$") ||
                Now-state.GetProperty("updated").GetInt64()>600)
                return Results.Conflict(new {error="任务已变化或巡检已过期，请刷新"});
            if (retire<0 && phase=="activate" && (data.Devices.Count==0 || !data.Devices.All(d=>Ready(d,state))))
                return Results.Conflict(new {error="需至少一台登记设备，且所有设备须在 24 小时内确认安装"});
            var first=data.History.LastOrDefault(v=>v.Proposal==proposal);
            bool second=first!=null && !first.Complete && Now>=first.At && Now-first.At<86400;
            if (second && first!.Subject==sub)
                return Results.Conflict(new {error="请另一名平台管理员独立复核"});
            data.History.Add(new(sub,actor,proposal,Now,second));
            if(second && retire>=0) data.Devices.RemoveAt(retire);
            Save(data);
            log.LogInformation("CA approval {Proposal} by {Subject}, quorum {Quorum}",proposal,sub,second);
            if (second && retire<0)
            {
                using var marker=File.Open(Base+"queue/"+proposal,FileMode.CreateNew,FileAccess.Write);
            }
            return Results.Ok(new {queued=second});
        }
    }

    static bool Valid(SplitDns p,string host)
    {
        static bool IP(string? value)=>System.Net.IPAddress.TryParse(value,out var ip)&&ip.ToString()==value&&
            ip.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork && ip.GetAddressBytes()[0] is >0 and <224 and not 127;
        static bool Profile(string? adapter,string? pool) =>
            adapter=="" && pool=="" || adapter is { Length: >0 and <=128 } && !adapter.Any(char.IsControl) &&
            adapter.Trim()==adapter && (adapter=="auto" && pool=="auto" ||
            System.Net.IPNetwork.TryParse(pool,out var network) && network.PrefixLength>=8 &&
            network.ToString()==pool && IP(network.BaseAddress.ToString()));
        var profiles=new[]{(p.Interface,p.CIDR),(p.SangforInterface,p.SangforCIDR),(p.HuaweiInterface,p.HuaweiCIDR)};
        if(!profiles.All(t=>Profile(t.Item1,t.Item2)) || !profiles.Any(t=>t.Item1!=""))return false;
        if(p.Mode=="" && (p.Interface!="auto" || p.SangforInterface!="" || p.HuaweiInterface!=""))return false;
        var explicitProfiles=profiles.Where(t=>t.Item1 is not ("" or "auto")).ToArray();
        if(explicitProfiles.Select(t=>t.Item1).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=explicitProfiles.Length)return false;
        return p.Domain is {Length:>2 and <=253} && p.Domain.Contains('.') &&
            Uri.CheckHostName(p.Domain)==UriHostNameType.Dns && p.Domain==p.Domain.ToLowerInvariant() &&
            host.EndsWith("."+p.Domain,StringComparison.OrdinalIgnoreCase) &&
            IP(p.PortalIP)&&IP(p.Primary)&&(p.Secondary==""||IP(p.Secondary))&&p.Primary!=p.Secondary &&
            p.Mode is ("" or "auto" or "native" or "managed");
    }

    // The download contains a one-use invitation, never an enrolled device token.
    internal static IResult Installer(HttpContext ctx,bool pairing=false)
    {
        ctx.Response.Headers.CacheControl="no-store";
        var sub=ctx.User.FindFirstValue("sub");
        if(string.IsNullOrEmpty(sub))return Results.Forbid();
#if CA_TEST
        const string exe="./EndpointSetup.exe";
#else
        const string exe="/opt/trustforge/deploy/ca/EndpointSetup.exe";
#endif
        if(!File.Exists(exe)||!File.Exists(Base+"signing.pem")||!File.Exists(Base+"status.json"))
            return Results.Conflict(new {error="请管理员先安装客户端组件并固定离线签名公钥"});
        var key=File.ReadAllBytes(Base+"signing.pem");
        var state=State();
        if(state.GetProperty("pin").GetString()!=Hash(key))return Results.Conflict();
        var code=Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(pairing?16:32));
        // Separate namespaces keep personal downloads valid during pairing.
        var ticket=pairing?Hash(Encoding.ASCII.GetBytes("pair:"+code)):code;
        var subject=(pairing?"pair:":"")+sub;
        lock(Gate)
        {
            var data=Load();
            data.Invitations.RemoveAll(x=>x.Until<=Now || x.Subject==subject);
            if(data.Invitations.Count>=5000)return Results.StatusCode(429);
            data.Invitations.Add(new(subject,ctx.User.FindFirstValue("preferred_username")??sub,Hash(Encoding.ASCII.GetBytes(ticket)),Now+(pairing?600:86400)));
            Save(data);
        }
        if(pairing)return Results.Ok(new {code});
        var body=JsonSerializer.SerializeToUtf8Bytes(new {invite=code,portal="https://"+ctx.Request.Host.Value,
            pin=Hash(key),key,minimum=state.TryGetProperty("distributed",out var v)?v.GetInt64():1L});
        using var output=new MemoryStream();
        using(var input=File.OpenRead(exe))input.CopyTo(output);
        output.Write(body);
        output.Write(BitConverter.GetBytes(body.Length));
        return Results.File(output.ToArray(),"application/octet-stream","TrustForge-Setup.exe");
    }

    internal static IResult Apply(Join input)
    {
        if(string.IsNullOrWhiteSpace(input.Name)||input.Name.Length>80||input.Name.Any(char.IsControl)||
            input.Key is not {Length:64}||!input.Key.All(Uri.IsHexDigit)||input.Invite is not {Length:64})return Results.BadRequest();
        lock(Gate)
        {
            var data=Load();
            var invite=data.Invitations.FirstOrDefault(x=>x.Until>Now && x.Hash==Hash(Encoding.ASCII.GetBytes(input.Invite)));
            if(invite==null)return Results.Unauthorized();
            data.Waiting.RemoveAll(x=>Now-x.At>=86400);
            bool existing=data.Devices.Any(d=>d.Key==input.Key);
            var prior=data.Waiting.FirstOrDefault(x=>x.Key==input.Key);
            var owner=invite.Subject.StartsWith("pair:",StringComparison.Ordinal)?invite.Subject[5..]:invite.Subject;
            if(prior!=null && (prior.Subject!=owner || prior.Name!=input.Name))return Results.Conflict();
            if(!existing&&prior==null)
            {
                if(data.Waiting.Count>=1000)return Results.Conflict();
                data.Waiting.Add(new(input.Name,input.Key,Now,invite.User,owner));
            }
            data.Invitations.Remove(invite);
            Save(data);
            if(existing)return Results.StatusCode(208);
            return Results.NoContent();
        }
    }

    // This heartbeat never updates the certificate receipt or its freshness.
    internal static IResult Network(NetworkReport input,HttpRequest request,HttpResponse response)
    {
        string header=request.Headers.Authorization.ToString();
        if(header.Length!=71 || !header.StartsWith("Device ",StringComparison.Ordinal)) return Results.Unauthorized();
        if(input.Revision<0 || input.Adapter is null or { Length: >128 } || input.Prefix is null or { Length: >64 } ||
           input.Adapter.Any(char.IsControl) || input.Prefix.Any(char.IsControl) || input.OS is not ("windows" or "linux") ||
           input.Mode is not ("primary" or "secondary" or "unreachable" or "conflict" or "native" or "disabled" or "offline") ||
           input.VPN is not ("" or "openvpn" or "sangfor" or "openvpn-native" or "huawei" or "huawei-native" or "sangfor-native" or "multiple") || input.Ticket is null || input.Ticket.Length>32) return Results.BadRequest();
        string key=Hash(Encoding.ASCII.GetBytes(header[7..]));
        lock(Gate)
        {
            var data=Load();
            int i=data.Devices.FindIndex(d=>d.Key==key);
            if(i<0) return Results.Unauthorized();
            var device=data.Devices[i];
            if(input.Ticket!="")
            {
                if(input.Ticket!=device.Pending || Now-device.Requested>=900) return Results.Conflict();
                device=device with { Diagnostic=input with {Ticket=""},Tested=Now,Pending="" };
            }
            if(device.Pending!="" && Now-device.Requested<900)
            {
                response.Headers["X-TrustForge-Diagnostic"]=device.Pending;
                response.Headers.CacheControl="no-store";
                return Results.StatusCode(202);
            }
            if(input.Ticket!="" || Now-device.Heartbeat>=240 || device.Network?.Revision!=input.Revision || device.Network?.Prefix!=input.Prefix || device.Network?.Adapter!=input.Adapter || device.Network?.HasBackup!=input.HasBackup || device.Network?.VPN!=input.VPN || device.Network?.Mode!=input.Mode ||
                device.Network?.System!=input.System || device.Network?.Primary!=input.Primary || device.Network?.Secondary!=input.Secondary)
            {
                data.Devices[i]=device with { Network=input with {Ticket=""},Heartbeat=Now };
                Save(data);
            }
            // Older Windows clients only understand OpenVPN. Withdraw instead of silently
            // interpreting a multi-vendor/auto policy as permission to change DNS.
            var protocol=request.Headers["X-TrustForge-Policy"].ToString();
            if(data.Revision>input.Revision && (protocol=="2" || (protocol=="1" && input.OS=="windows")))
            {
                response.Headers.CacheControl="no-store";
                var policy=data.Policy;
                if(protocol=="1" && policy is { Mode: not "" })
                    return Results.Ok(new {data.Revision,policy=(SplitDns?)null,upgradeRequired=true});
                return Results.Ok(new {data.Revision,policy});
            }
            return Results.NoContent();
        }
    }

    // Device-specific bearer secrets have no interactive login or administration rights.
    internal static IResult Report(AgentReport input, HttpRequest request)
    {
        var header=request.Headers.Authorization.ToString();
        if (header.Length!=71 || !header.StartsWith("Device ",StringComparison.Ordinal) ||
            input.Status is not ("check" or "installed" or "failed") || input.Fingerprint is null ||
            input.Fingerprint.Length>64 || !input.Fingerprint.All(Uri.IsHexDigit) || input.Sequence<0)
            return Results.Unauthorized();
        string key=Hash(Encoding.ASCII.GetBytes(header[7..]));
        lock(Gate)
        {
            var data=Load();
            int i=data.Devices.FindIndex(d=>d.Key==key);
            if(i<0) return Results.Unauthorized();
            var device=data.Devices[i];
            if(input.Status!="check" || !File.Exists(Base+"update.json"))
            {
                data.Devices[i]=device with {Status=input.Status,Fingerprint=input.Fingerprint,Sequence=input.Sequence,Seen=Now};
                Save(data);
                return Results.NoContent();
            }
            return Results.Bytes(File.ReadAllBytes(Base+"update.json"),"application/json");
        }
    }
}
