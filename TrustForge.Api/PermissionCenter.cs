using System.Security.Claims;
using System.Text.Json;

namespace TrustForge.Api;

internal record PermissionPerson(Guid Id,string Name,bool Enabled,string[] Roles);
internal record PermissionCommand(string Action,Guid Request,Guid Target,string Role,bool Grant);
internal record PermissionEvent(Guid Request,Guid Target,string Username,string Role,bool Grant,
    Guid Actor,string Operator,string Action,long At);
internal sealed class PermissionCenter(IConfiguration configuration,ILogger<PermissionCenter> log)
{
    internal static readonly string[] Applications=["MailboxAdmin","DnsAdmin","CloudAdmin"];
    internal static readonly string[] Choices=["SuperAdmin","PlatformAdmin","Inheritance",..Applications,"CertificateOperator","Auditor"];
    static readonly string[] RealmRoles=["PlatformAdmin","CertificateOperator","Auditor"];
    readonly string PathName="/var/lib/trustforge/mailboxes/permissions.history";
    internal PermissionCenter(IConfiguration config,ILogger<PermissionCenter> logger,string testFile):this(config,logger)
        =>PathName=testFile;
    readonly string realm=configuration["Authentication:Authority"]?.TrimEnd('/')??"";
    private readonly SemaphoreSlim gate=new(1,1);
    private record Journal(string Realm,List<PermissionEvent> Events);
    static long Now()=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private List<PermissionEvent> Read()
    {
        Journal journal;
        try{journal=JsonSerializer.Deserialize<Journal>(File.ReadAllBytes(PathName))!;}
        catch(FileNotFoundException){return [];}
        catch(DirectoryNotFoundException){return [];}
        if(journal.Realm!=realm || realm.Length==0)throw new InvalidDataException("Permission realm mismatch");
        return journal.Events;
    }
    private void Record(List<PermissionEvent> entries,PermissionEvent e)
    {
        entries.Add(e);
        var temp=PathName+"."+Guid.NewGuid().ToString("N");
        try{
            var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write};
            if(!OperatingSystem.IsWindows())options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            using(var f=new FileStream(temp,options)){
                JsonSerializer.Serialize(f,new Journal(realm,entries));
                f.Flush(true);
            }
            File.Move(temp,PathName,true);
        }finally{File.Delete(temp);}
        log.LogInformation("Permission decision {Action} actor={Actor} target={Target} role={Role} grant={Grant} request={Request}",
            e.Action,e.Actor,e.Target,e.Role,e.Grant,e.Request);
    }
    internal static PermissionEvent? Last(List<PermissionEvent> events,Guid target,string role)=>
        events.LastOrDefault(e=>e.Target==target && e.Role==role && e.Action=="approved");
    internal static bool Has(List<PermissionEvent> events,Guid target,string role)=>Last(events,target,role)?.Grant==true;
    internal static PermissionEvent[] Pending(List<PermissionEvent> events,long now)=>
        events.GroupBy(e=>e.Request).Select(g=>g.Last()).Where(e=>e.Action=="requested" && e.At<=now && now-e.At<86400).ToArray();
    static Guid[] Supers(List<PermissionEvent> events)=>events.Where(e=>e.Role=="SuperAdmin").Select(e=>e.Target).Distinct()
        .Where(id=>Has(events,id,"SuperAdmin")).ToArray();
    internal static PermissionEvent? Inherited(List<PermissionEvent> events,Guid target)
    {
        var tier=Last(events,target,"PlatformAdmin");
        if(tier is {Grant:false})return null;
        return events.LastOrDefault(e=>e.Target==target && e.Action=="approved" &&
            e.Role is "SuperAdmin" or "Inheritance" or "PlatformAdmin") is {Grant:true} active ? active:null;
    }
    internal PermissionEvent? Inheritance(Guid target)=>Inherited(Read(),target);
    internal Dictionary<Guid,PermissionEvent> InheritedMembers(){
        var events=Read();
        return events.Select(e=>e.Target).Distinct().Select(id=>Inherited(events,id)).OfType<PermissionEvent>().ToDictionary(e=>e.Target);
    }
    internal Func<Guid,string?> UserProtection(bool actorIsSuper)
    {
        var entries=Read();
        return id=>Has(entries,id,"SuperAdmin") ? "super" :
            !actorIsSuper && Applications.Any(r=>Has(entries,id,r)) ? "elevated" : null;
    }
    internal bool Super(Guid id)=>Has(Read(),id,"SuperAdmin");
    internal bool Elevated(Guid id){
        var entries=Read();
        return Applications.Any(r=>Has(entries,id,r)) || Has(entries,id,"SuperAdmin");
    }
    internal bool ResetStarted(Guid id)=>Read().Any(e=>e.Target==id && e.Role=="PasswordReset");

    internal static bool FirstAdmin(List<PermissionEvent> events,Guid actor)=>
        Supers(events) is [var owner] && owner==actor &&
        !events.Any(e=>e.Role=="PlatformAdmin" && e.Action is "applying" or "verify" or "approved");

    internal static bool Allowed(List<PermissionEvent> events,PermissionEvent p,Guid reviewer,long now)
    {
        if(!Choices.Contains(p.Role) || p.Actor==reviewer || (p.Grant && p.Target==reviewer) ||
            !Pending(events,now).Contains(p))return false;
        var supers=Supers(events);
        if(p.Role=="SuperAdmin")return p.Grant ? supers.Length==0 && p.Target==p.Actor :
            supers.Length>1 && supers.Contains(p.Target) && (supers.Contains(p.Actor) || supers.Contains(reviewer));
        if(p.Role=="PlatformAdmin" && !p.Grant && supers.Contains(p.Target))return false;
        if(supers.Length==0)return false;
        return supers.Contains(p.Actor) || supers.Contains(reviewer);
    }

    // Only the managed issuer's stable subject is a key. Never accept local scopes from a client token.
    internal async Task Enrich(HttpContext context,ConsoleIdentity identity)
    {
        var user=context.User;
        if(user.Identity is not ClaimsIdentity principal || !principal.IsAuthenticated)return;
        foreach(var c in principal.FindAll("role").Where(c=>Applications.Contains(c.Value) ||
            c.Value is "SuperAdmin" or "ApplicationAdmin" or "Inheritance" or "Employee").ToArray())principal.RemoveClaim(c);
        if(!Guid.TryParse(user.FindFirstValue("sub"),out var id))return;
        var events=Read();
        var direct=Applications.Where(role=>Has(events,id,role)).ToArray();
        var privileged=RealmRoles.Any(user.IsInRole);
        if(direct.Length!=0 || privileged && events.Count!=0){
            var current=await identity.PermissionUser(id,context.RequestAborted);
            if(current is not {Enabled:true})throw new UnauthorizedAccessException();
            foreach(var c in principal.FindAll("role").Where(c=>RealmRoles.Contains(c.Value)&&!current.Roles.Contains(c.Value)).ToArray())
                principal.RemoveClaim(c);
            void Add(string role){if(!user.IsInRole(role))principal.AddClaim(new("role",role));}
            foreach(var role in direct)Add(role);
            if(user.IsInRole("PlatformAdmin")){
                if(Has(events,id,"SuperAdmin"))Add("SuperAdmin");
                if(Inherited(events,id)!=null){
                    Add("Inheritance");
                    foreach(var role in Applications)Add(role);
                }
            }else if(direct.Length>0 || user.IsInRole("CertificateOperator"))Add("ApplicationAdmin");
        }
        if(user.IsInRole("CertificateOperator") && !user.IsInRole("PlatformAdmin") && !user.IsInRole("ApplicationAdmin"))
            principal.AddClaim(new("role","ApplicationAdmin"));
        if(!RealmRoles.Any(user.IsInRole) && !Applications.Any(user.IsInRole))principal.AddClaim(new("role","Employee"));
    }

    internal async Task<IResult> Decide(PermissionCommand command,ClaimsPrincipal user,ConsoleIdentity kc,CancellationToken ct)
    {
        if(!Guid.TryParse(user.FindFirstValue("sub"),out var actor))return Results.Forbid();
        await gate.WaitAsync(ct);
        try{
            var actorName=await kc.PlatformAdminName(actor,ct);
            if(actorName==null)return Results.Forbid();
            var events=Read();
            var now=Now();
            var open=Pending(events,now);
            if(command.Action=="first-platform"){
                if(!FirstAdmin(events,actor) || !user.IsInRole("SuperAdmin") || actor==command.Target ||
                   command.Role!="PlatformAdmin" || !command.Grant)return Results.Forbid();
                if(open.Any(e=>e.Target==command.Target || e.Role=="PlatformAdmin"))
                    return Results.Conflict(new{error="请先在权限中心取消待处理的平台管理员或目标账号申请"});
                if(!await kc.SolePlatformAdmin(actor,ct))
                    return Results.Conflict(new{error="已有其他平台管理员或无法确认唯一性，请使用双人审批"});
                var first=await kc.PermissionUser(command.Target,ct);
                if(first is not {Enabled:true} || first.Roles.Contains("PlatformAdmin") ||
                    await kc.PlatformAdminName(actor,ct)!=actorName)return Results.Forbid();
                var grant=new PermissionEvent(Guid.NewGuid(),first.Id,first.Name,"PlatformAdmin",true,actor,actorName,"initial",now);
                Record(events,grant);
                Record(events,grant with{Action="applying"});
                try{await kc.SetApprovedRole(first.Id,"PlatformAdmin",true,ct);}
                catch{Record(events,grant with{Action="verify"});throw;}
                Record(events,grant with{Action="approved"});
                return Results.NoContent();
            }
            if(command.Action=="request"){
                if(!Choices.Contains(command.Role) || open.Any(e=>e.Target==command.Target))return Results.Conflict(new{error="角色无效或已有待审批申请"});
                var supers=Supers(events);
                if(command.Role=="SuperAdmin" && (command.Grant ? supers.Length!=0 : supers.Length<=1))
                    return Results.Conflict(new{error="系统只允许一名超级管理员，可另外授权多名平台管理员"});
                if(command.Role=="PlatformAdmin" && !command.Grant && supers.Contains(command.Target))
                    return Results.Conflict(new{error="不能撤销超级管理员的平台角色"});
                var target=await kc.PermissionUser(command.Target,ct);
                if(target==null || command.Grant && !target.Enabled)return Results.Conflict(new{error="目标用户已停用或不存在"});
                if(command.Role is "SuperAdmin" or "Inheritance" && command.Grant && !target.Roles.Contains("PlatformAdmin"))
                    return Results.Conflict(new{error="请先授予平台管理员角色"});
                if((command.Role=="Inheritance" || command.Role=="MailboxAdmin" && command.Grant) && Has(events,target.Id,"SuperAdmin"))
                    return Results.Conflict(new{error="超级管理员已继承应用管理权限"});
                bool active=RealmRoles.Contains(command.Role)?target.Roles.Contains(command.Role):
                    command.Role=="Inheritance"?Inherited(events,target.Id)!=null:Has(events,target.Id,command.Role);
                if(active==command.Grant)return Results.Conflict(new{error="当前权限已满足该操作"});
                if(Supers(events).Length==0 && !(command.Role=="SuperAdmin" && command.Grant && actor==target.Id))
                    return Results.Conflict(new{error="请先由现有平台管理员申请首位超级管理员，并由另一人复核"});
                Record(events,new(Guid.NewGuid(),target.Id,target.Name,command.Role,command.Grant,actor,actorName,"requested",now));
                return Results.NoContent();
            }
            var p=open.SingleOrDefault(e=>e.Request==command.Request);
            if(p==null)return Results.Conflict(new{error="申请已处理或已过期"});
            var decision=p with{Actor=actor,Operator=actorName,At=now};
            if(command.Action=="reject"){
                Record(events,decision with{Action=actor==p.Actor?"cancelled":"rejected"});
                return Results.NoContent();
            }
            if(command.Action!="approve" || !Allowed(events,p,actor,now) || await kc.PlatformAdminName(p.Actor,ct)!=p.Operator)
                return Results.Forbid();
            var person=await kc.PermissionUser(p.Target,ct);
            if(person==null || person.Name!=p.Username || (p.Grant && !person.Enabled) ||
                (p.Grant && p.Role is "SuperAdmin" or "Inheritance" && !person.Roles.Contains("PlatformAdmin")))
                return Results.Conflict(new{error="目标身份已变更，请重新申请"});
            if(RealmRoles.Contains(p.Role)){
                if(person.Roles.Contains(p.Role)==p.Grant)return Results.Conflict(new{error="角色已变更，请核对身份源"});
                Record(events,decision with{Action="applying"});
                try{await kc.SetApprovedRole(p.Target,p.Role,p.Grant,ct);}
                catch{
                    Record(events,decision with{Action="verify"});
                    throw;
                }
            }
            Record(events,decision with{Action="approved"});
            return Results.NoContent();
        }finally{gate.Release();}
    }

    internal async Task<IResult> Reset(Guid id,string username,ClaimsPrincipal user,ConsoleIdentity kc,HttpResponse response,CancellationToken ct)
    {
        response.Headers.CacheControl="no-store";
        if(!Guid.TryParse(user.FindFirstValue("sub"),out var actor) || actor==id)return Results.Forbid();
        await gate.WaitAsync(ct);
        try{
            var events=Read();
            var by=await kc.PlatformAdminName(actor,ct);
            if(by==null || !user.IsInRole("PlatformAdmin"))return Results.Forbid();
            if(Elevated(id) || Pending(events,Now()).Any(e=>e.Target==id))
                return Results.Conflict(new{error="请先处理特权角色或待审申请"});
            var employee=await kc.PermissionUser(id,ct);
            if(employee==null || employee.Name!=username)return Results.Conflict(new{error="账号已变更，请刷新后核对"});
            var entry=new PermissionEvent(Guid.NewGuid(),id,employee.Name,"PasswordReset",false,actor,by,"applying",Now());
            if(string.IsNullOrEmpty(username) || username.Length>256)return Results.BadRequest();
            Record(events,entry);
            string? password;
            try{password=await kc.ResetEmployee(id,username,ct);}
            catch{Record(events,entry with{Action="verify"});return Results.Conflict(new{error="重置结果待核对，请检查身份服务及密码策略"});}
            Record(events,entry with{Action=password==null?"denied":"reset"});
            return password==null?Results.Conflict(new{error="仅可重置已启用的本地普通员工，请核对账号和权限"}):
                Results.Ok(new{temporaryPassword=password});
        }finally{gate.Release();}
    }

    internal IResult View(ClaimsPrincipal user,HttpResponse response)
    {
        response.Headers.CacheControl="no-store";
        var events=Read();
        var members=events.Select(e=>e.Target).Distinct().Select(id=>new{
            id,roles=Choices.Where(role=>Has(events,id,role)).ToArray(),inherited=Inherited(events,id)!=null
        });
        return Results.Ok(new {me=user.FindFirstValue("sub"),bootstrap=Supers(events).Length==0,
            firstPlatform=user.IsInRole("SuperAdmin") && Guid.TryParse(user.FindFirstValue("sub"),out var owner) && FirstAdmin(events,owner),
            members,pending=Pending(events,Now()),audit=events.TakeLast(200).Reverse()});
    }
}
