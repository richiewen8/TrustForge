using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TrustForge.Api;

internal sealed record MailEmployee(Guid Id, string Username, string Email, bool Verified, bool Authorized);
internal sealed record MailLink(Guid Subject, string Issuer, string Email, uint Account, bool Frozen);
internal sealed record MailRow(MailEmployee Employee, string Address, string State, bool Linked, long? Limit, bool Bound=false, bool Suspended=false, uint? AccountId=null)
{
    public string? Signature=>Linked?SignatureSync.State(Employee.Id):null;
}
internal sealed record MailAction(string Action, string Address, int QuotaMiB = 0, uint? AccountId=null);

// Only manages Mailnora User accounts. The OIDC subject association inside Mailnora
// is completed by Mailnora during the user's first verified sign-in.
internal sealed class EnterpriseMail(IServiceScopeFactory scopes, IHttpClientFactory clients,
    IConfiguration settings, ILogger<EnterpriseMail> log) : BackgroundService
{
    private readonly SemaphoreSlim gate = new(1);
    private readonly ConcurrentDictionary<Guid,MailRow> rows = new();
    private readonly string issuer = settings["Authentication:Authority"]?.TrimEnd('/') ?? "";
    internal const string Root = "/var/lib/trustforge/mailboxes";
    private volatile string? last;
    private volatile string? failure;
    private readonly SemaphoreSlim wake = new(0,1);

    private readonly ConcurrentDictionary<Guid,byte> priority = new();
    private volatile bool scanning;

    private static string PendingPath(Guid id)=>Path.Combine(Root,id.ToString("N")+".mail-pending");
    internal static void MarkPending(Guid id)
    {
        try { File.WriteAllText(PendingPath(id),"unconfirmed"); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { /* The user list also checks live membership. */ }
    }
    internal static void ClearPending(Guid id)
    {
        try { File.Delete(PendingPath(id)); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
    }

    internal string UserStatus(Guid id,bool enabled,bool safeGroup,bool member,bool access)
    {
        if(!enabled)return "disabled";
        rows.TryGetValue(id,out var row);
        if(row is {Suspended:true} or {State:"frozen"})return "frozen";
        if(!safeGroup)return "group";
        if(!member)
        {
            if(access)return "alternate";
            return File.Exists(PendingPath(id)) || row?.Linked==true ? "lost" : "off";
        }
        if(!access)return "role";
        if(failure!=null)return "unknown";
        return row?.State switch {
            "linked"=>row.Bound?"ready":"binding",
            "missing"=>"missing",
            "unverified"=>"verify",
            "access" or null=>"pending",
            _=>"review"
        };
    }

    internal async Task CheckGrant(MailEmployee employee,CancellationToken ct)
    {
        var config=MailConfig.Load()??throw new MailProblem("disabled");
        using var http=clients.CreateClient("Mailnora");
        var api=new MailnoraClient(http,config);
        await api.Check(issuer,ct);
        var links=Links();
        if(!links.TryGetValue(employee.Id,out var link)){
            await CheckAddress(config,api,employee.Username,employee.Email,links.Values,ct);
            return;
        }
        if(link.Frozen || !employee.Verified || link.Issuer!=issuer || link.Email!=employee.Email)
            throw new MailProblem("changed");
        var box=await api.Find(Local(link.Email,config.Domain),ct);
        if(box==null || box.Id!=link.Account || box.Frozen || box.Suspended || !box.Bound)
            throw new MailProblem("protected");
    }

    internal string? Workspace(Guid subject, bool authorized)
    {
        if (!authorized) return File.Exists(MailConfig.FileName) ? "access" : null;
        if (!rows.TryGetValue(subject, out var row)) return "open";
        if (row.Suspended || row.State=="frozen") return "frozen";
        return row.State switch {
            "missing" => "missing",
            "unverified" => "unverified",
            "changed" or "conflict" or "protected" => "review",
            _ => "open"
        };
    }

    internal void Refresh(Guid? id=null)
    {
        if (id.HasValue) priority[id.Value]=0;
        try { wake.Release(); } catch (SemaphoreFullException) { }
    }

    internal IResult List(string? search, int? offset)
    {
        var config = MailConfig.Load();
        var matches = rows.Values.Where(r=>r.Address.Contains(search??"", StringComparison.OrdinalIgnoreCase)
            || r.Employee.Username.Contains(search??"", StringComparison.OrdinalIgnoreCase))
            .OrderBy(r=>r.Employee.Username).Skip(Math.Max(0,offset??0)).Take(21).ToArray();
        return Results.Ok(new { enabled=config!=null, config?.Domain, config?.Automatic,
            last, failure, scanning, more=matches.Length>20, rows=matches.Take(20) });
    }

    private static string PathFor(Guid id) => Path.Combine(Root,id.ToString("N")+".json");
    internal static Dictionary<Guid,MailLink> Links()
    {
        if (!Directory.Exists(Root)) return [];
        return Directory.EnumerateFiles(Root,"*.json")
            .Select(p=>JsonSerializer.Deserialize<MailLink>(File.ReadAllBytes(p))!).ToDictionary(l=>l.Subject);
    }

    private static void Save(MailLink link)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        Directory.CreateDirectory(Root, UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        var path=PathFor(link.Subject);
        var tmp=path+"."+Guid.NewGuid().ToString("N");
        try {
            using (var file=new FileStream(tmp,new FileStreamOptions { Mode=FileMode.CreateNew,Access=FileAccess.Write,
                UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite }))
            {
                JsonSerializer.Serialize(file,link);
                file.Flush(true);
            }
            File.Move(tmp,path,true);
        } finally { File.Delete(tmp); }
    }

    internal async Task<IResult> Diagnose(CancellationToken ct)
    {
        try {
            var cfg=MailConfig.Load()??throw new MailProblem("disabled");
            using var http=clients.CreateClient("Mailnora");
            await new MailnoraClient(http,cfg).Check(issuer,ct);
            return Results.Ok(new {ok=true});
        } catch(Exception e) when(!ct.IsCancellationRequested) {
            return Results.Ok(new {ok=false,reason=Error(e)});
        }
    }
    internal static string Error(Exception ex) => ex switch {
        MailProblem p => p.Message,
        HttpRequestException {HttpRequestError:HttpRequestError.NameResolutionError} => "mailDns",
        HttpRequestException {HttpRequestError:HttpRequestError.SecureConnectionError} => "mailTls",
        HttpRequestException {HttpRequestError:HttpRequestError.ConnectionError} => "mailConnect",
        OperationCanceledException => "mailTimeout",
        HttpRequestException {StatusCode:System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden} => "credentials",
        _ => "unavailable"
    };

    internal static string Local(string address, string domain)
    {
        var parts=address.Split('@');
        if(parts.Length!=2 || parts[1]!=domain || !Regex.IsMatch(parts[0],@"\A[a-z0-9][a-z0-9._-]{0,63}\z")
            || parts[0].EndsWith('.') || parts[0].Contains("..")
            || parts[0] is "admin" or "administrator" or "root" or "postmaster" or "abuse")
            throw new MailProblem("address");
        return parts[0];
    }

    internal static async Task CheckAddress(MailConfig config, MailnoraClient api, string username,
        string address, IEnumerable<MailLink> links, CancellationToken ct)
    {
        var name=Local(address,config.Domain);
        if (name!=username || name.StartsWith("service-account-",StringComparison.Ordinal))
            throw new MailProblem("address");
        if (links.Any(l=>l.Email==address) || await api.Find(name,ct)!=null)
            throw new MailProblem("conflict");
    }

    internal async Task CheckNew(NewUser body, CancellationToken ct)
    {
        var config=MailConfig.Load()??throw new MailProblem("disabled");
        using var http=clients.CreateClient("Mailnora");
        var api=new MailnoraClient(http,config);
        await api.Check(issuer,ct);
        await CheckAddress(config,api,body.Username,body.Email,Links().Values,ct);
    }

    internal static async Task<MailRow> Apply(MailConfig config, MailnoraClient api, MailEmployee employee,
        Dictionary<Guid,MailLink> links, string issuer, MailAction? request, Action<MailLink> persist, CancellationToken ct)
    {
        links.TryGetValue(employee.Id,out var link);
        var address=link?.Email??employee.Email;
        var action=request?.Action;
        if (request!=null && (request.Address!=address || action is not ("create" or "bind" or "freeze" or "restore" or "quota")))
            throw new MailProblem("changed");
        if (link!=null && link.Issuer!=issuer) throw new MailProblem("changed");
        if (action!="freeze" && !(request==null && link!=null && !employee.Authorized))
        {
            if (!employee.Authorized) throw new MailProblem("access");
            if (!employee.Verified) throw new MailProblem("unverified");
            if (address!=employee.Email) throw new MailProblem("changed");
        }
        var name=Local(address,config.Domain);
        if (link==null && links.Values.Any(x=>x.Subject!=employee.Id && x.Email==address)) throw new MailProblem("conflict");
        var box=await api.Find(name,ct);
        if (request!=null && request.AccountId!=box?.Id && action!="freeze") throw new MailProblem("changed");
        if (link==null)
        {
            if (action is "restore" or "quota" or "freeze") throw new MailProblem("changed");
            if (box==null)
            {
                if (action=="bind") throw new MailProblem("changed");
                if (action==null && !config.Automatic) return new(employee,address,"missing",false,null);
                var id=await api.Create(name,ct);
                box=await api.Find(name,ct);
                if (box==null || box.Id!=id) throw new MailProblem("changed");
            }
            else if (action!="bind")
            {
                if (action!=null) throw new MailProblem("changed");
                if (box.Frozen) throw new MailProblem("protected");
                return new(employee,address,"existing",false,box.Limit,box.Bound,box.Suspended,box.Id);
            }
            if (box.Frozen || links.Values.Any(x=>x.Account==box.Id)) throw new MailProblem("conflict");
            link=new(employee.Id,issuer,address,box.Id,false);
            persist(link);
            links[employee.Id]=link;
        }
        else if (box==null || box.Id!=link.Account || action is "bind" or "create")
            throw new MailProblem("changed");

        // Persist freeze intent before writing remotely. A lost response must not silently unfreeze a leaver.
        if (!employee.Authorized || action=="freeze")
        {
            if (!link.Frozen && box.Frozen) throw new MailProblem("protected");
            if (!link.Frozen)
            {
                link=link with {Frozen=true};
                persist(link);
                links[employee.Id]=link;
            }
        }
        if (box.Frozen && !link.Frozen) throw new MailProblem("protected");
        var operation=action=="restore" && link.Frozen ? "restore" :
            link.Frozen && !box.Frozen ? "freeze" : action=="quota" ? "quota" : null;
        if (action=="restore" && !link.Frozen)throw new MailProblem("changed");
        if (operation!=null)
        {
            var quota=request?.QuotaMiB??0;
            if (operation!=action && action=="quota") throw new MailProblem("changed");
            if (operation!="restore" || box.Frozen) await api.Modify(name,operation,quota,ct);
            box=await api.Find(name,ct);
            if (box==null || box.Id!=link.Account ||
                box.Frozen!=(link.Frozen && operation!="restore") ||
                operation=="quota" && box.Limit!=quota) throw new MailProblem("update");
            if (operation=="restore")
            {
                link=link with {Frozen=false};
                persist(link);
                links[employee.Id]=link;
            }
        }
        return new(employee,address,box.Frozen?"frozen":"linked",true,box.Limit,box.Bound,box.Suspended,box.Id);
    }

    private async Task Run(Guid? target, MailAction? request, string actor, CancellationToken ct)
    {
        var config=MailConfig.Load();
        if (config==null) { rows.Clear(); if(target!=null)throw new MailProblem("disabled"); return; }
        using var http=clients.CreateClient("Mailnora");
        var api=new MailnoraClient(http,config);

        await api.Check(issuer,ct);
        var links=Links();
        var seen=new HashSet<Guid>();
        async Task Process(Guid id,ConsoleIdentity identity)
        {
            if(!seen.Add(id))return;
            var employee=new MailEmployee(id,"—","",false,false);
            var prior=links.GetValueOrDefault(id);
            try {
                var current=await identity.MailEmployeeAsync(id,ct);
                if(current==null && prior==null)throw new MailProblem("changed");
                employee=current??employee;
                if(!employee.Authorized && prior==null && request==null){rows.TryRemove(id,out _);return;}
                var verify=request?.Action=="verify";
                if (verify)
                {
                    if (prior!=null || !employee.Authorized || employee.Verified || request!.Address!=employee.Email)
                        throw new MailProblem("changed");
                    await CheckAddress(config,api,employee.Username,employee.Email,links.Values,ct);
                    employee=await identity.VerifyEmployeeAsync(employee,ct);
                    log.LogInformation("Corporate mailbox attested actor={Actor} subject={Subject}",actor,id);
                }
                var row=await Apply(config,api,employee,links,issuer,verify?null:request,Save,ct);
                rows[id]=row;
                if(request!=null || prior!=links.GetValueOrDefault(id))
                    log.LogInformation("Mailbox actor={Actor} subject={Subject} action={Action} status={Status} quotaMiB={Quota}",
                        actor,id,request?.Action??"sync",row.State,request?.QuotaMiB);
            } catch(Exception ex) when (!ct.IsCancellationRequested) {
                if(ex is MailProblem { Message:"credentials" or "limited" or "unsupported" or "sso" } || ex is HttpRequestException or TaskCanceledException) throw;
                rows[id]=new(employee,prior?.Email??employee.Email,Error(ex),prior!=null,null);
                log.LogWarning("Mailbox actor={Actor} subject={Subject} action={Action} error={Error}",actor,id,request?.Action??"sync",Error(ex));
                if(target!=null)throw;
            }
        }
        if(target.HasValue)
        {
            using var scope=scopes.CreateScope();
            await Process(target.Value,scope.ServiceProvider.GetRequiredService<ConsoleIdentity>());
            return;
        }
        foreach(var id in priority.Keys)
        {
            using var scope=scopes.CreateScope();
            await Process(id,scope.ServiceProvider.GetRequiredService<ConsoleIdentity>());
            priority.TryRemove(id,out _);
        }
        foreach(var batch in links.Keys.ToArray().Chunk(50))
        {
            using var scope=scopes.CreateScope();
            var identity=scope.ServiceProvider.GetRequiredService<ConsoleIdentity>();
            foreach(var id in batch)await Process(id,identity);
        }
        for(int offset=0;;offset+=50)
        {
            using var scope=scopes.CreateScope();
            var identity=scope.ServiceProvider.GetRequiredService<ConsoleIdentity>();
            var page=await identity.MailPage(offset,ct);
            foreach(var id in page.Ids)await Process(id,identity);
            if(!page.More)break;
        }
        foreach(var id in rows.Keys)if(!seen.Contains(id))rows.TryRemove(id,out _);
        last=DateTimeOffset.UtcNow.ToString("O");
        failure=null;
    }

    internal async Task<IResult> Change(Guid id, MailAction request, string? actor, CancellationToken ct)
    {
        if(!Guid.TryParse(actor,out var subject)||subject==id)return Results.Forbid();
        if(!await gate.WaitAsync(TimeSpan.FromSeconds(3),ct))return Results.Conflict(new {error="busy"});
        try {
            await Run(id,request,subject.ToString(),ct);
            return Results.NoContent();
        } catch(Exception ex) when(!ct.IsCancellationRequested) {
            return Results.Conflict(new {error=Error(ex)});
        } finally { gate.Release(); }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes=5;
        while(!stoppingToken.IsCancellationRequested)
        {
            await gate.WaitAsync(stoppingToken);
            scanning=true;
            try { await Run(null,null,"system",stoppingToken); }
            catch(Exception ex) when(!stoppingToken.IsCancellationRequested)
            {
                failure=Error(ex);
                log.LogWarning("Mailbox reconciliation failed: {Error}",failure);
            }
            finally { scanning=false; gate.Release(); }
            minutes=failure==null?5:Math.Min(30,minutes*2);
            await wake.WaitAsync(TimeSpan.FromMinutes(minutes),stoppingToken);
        }
    }
}
