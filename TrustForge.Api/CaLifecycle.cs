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
    internal sealed record NetworkReport(string OS, string Mode, bool Primary, bool Secondary, bool System, bool HTTPS, string Ticket, string VPN="",bool HasBackup=true);
    sealed record Device(string Name, string Key, string Status="new", string Fingerprint="", long Sequence=0, long Seen=0,
        NetworkReport? Network=null, long Heartbeat=0, string Pending="", long Requested=0,
        NetworkReport? Diagnostic=null, long Tested=0);
    sealed record Vote(string Subject, string User, string Proposal, long At, bool Complete);
    sealed class Registry
    {
        public List<Device> Devices {get;set;} = [];
        public List<Vote> History {get;set;} = [];
    }

    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    internal static IResult Download(string name)
    {
        string? path=name switch
        {
            "signing.pem" or "update.json" or "request.json" => Base+name,
            "TrustForgeEndpoint.msi" or "trustforge-agent" or "trustforge-agent.exe" or "install-windows.ps1" or "install-linux.sh" =>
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

    static JsonElement State() => JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Base+"status.json"));
    static bool Ready(Device device, JsonElement state) =>
        device.Status=="installed" && device.Sequence==state.GetProperty("counter").GetInt64()
        && device.Fingerprint==state.GetProperty("candidate").GetString()
        && device.Seen>=state.GetProperty("published").GetInt64() && Now-device.Seen<86400;
    static string Proposal(JsonElement state) => state.GetProperty("phase").GetString()+"-"+
        (state.TryGetProperty("digest",out var d)?d.GetString():"");

    internal static IResult Status()
    {
        lock(Gate)
        {
            if (!File.Exists(Base+"status.json")) return Results.Ok(new { available=false });
            var state=State();
            var data=Load();
            bool rollout=state.GetProperty("phase").GetString()=="activate";
            return Results.Ok(new { available=true, state, proposal=Proposal(state),
                devices=data.Devices.Select(d=>new {d.Name,d.Status,d.Fingerprint,d.Sequence,d.Seen,d.Network,d.Heartbeat,d.Diagnostic,d.Tested,pending=d.Pending!="" && Now-d.Requested<900,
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

    // This heartbeat never updates the certificate receipt or its freshness.
    internal static IResult Network(NetworkReport input,HttpRequest request,HttpResponse response)
    {
        string header=request.Headers.Authorization.ToString();
        if(header.Length!=71 || !header.StartsWith("Device ",StringComparison.Ordinal)) return Results.Unauthorized();
        if(input.OS is not ("windows" or "linux") ||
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
            if(input.Ticket!="" || Now-device.Heartbeat>=240 || device.Network?.HasBackup!=input.HasBackup || device.Network?.VPN!=input.VPN || device.Network?.Mode!=input.Mode ||
                device.Network?.Primary!=input.Primary || device.Network?.Secondary!=input.Secondary)
            {
                data.Devices[i]=device with { Network=input with {Ticket=""},Heartbeat=Now };
                Save(data);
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
