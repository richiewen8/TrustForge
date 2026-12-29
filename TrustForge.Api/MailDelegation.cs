using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TrustForge.Api;

internal record MailDecision(string Action, Guid Target, Guid Request);
internal record MailProbe(string Issuer, Guid Subject, long Issued);
internal record MailEvent(Guid Request, Guid Target, string Username, Guid Actor, string Operator, string Action, long At);
internal sealed class MailDelegation
{
    private static readonly SemaphoreSlim Gate = new(1);
    private const string FilePath="/var/lib/trustforge/mailboxes/delegation.history";
    private static List<MailEvent> Read(string issuer,string domain)
    {
        if (!File.Exists(FilePath)) return [];
        var doc=JsonSerializer.Deserialize<History>(File.ReadAllBytes(FilePath))!;
        if(doc.Issuer!=issuer || doc.Domain!=domain) throw new InvalidDataException("Review mail administrator realm");
        return doc.Events;
    }
    private record History(string Issuer,string Domain,List<MailEvent> Events);
    private static void Save(History h)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string tmp=FilePath+"."+Guid.NewGuid().ToString("N");
        try {
            var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.Write};
            if(!OperatingSystem.IsWindows()) options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            using(var f=new FileStream(tmp,options)){
                JsonSerializer.Serialize(f,h);
                f.Flush(true);
            }
            File.Move(tmp,FilePath,true);
        } finally { File.Delete(tmp); }
    }
    internal static MailEvent? Active(List<MailEvent> events, Guid target) =>
        events.LastOrDefault(e=>e.Target==target && e.Action is "grant" or "revoke") is {Action:"grant"} grant ? grant:null;
    internal static MailEvent? Pending(List<MailEvent> events,Guid target,long now) =>
        events.LastOrDefault(e=>e.Target==target) is {Action:"request" or "remove"} e && now>=e.At && now-e.At<86400 ? e:null;
    internal static MailEvent? Decide(List<MailEvent> events,MailDecision input,Guid actor,string by,string username,long now,PermissionEvent? inherited=null)
    {
        var target=input.Target;
        var pending=Pending(events,target,now);
        var active=Effective(events,target,inherited);
        if(input.Action is "request" or "remove"){
            if(pending!=null || (input.Action=="request")!=(active==null))return null;
            // Each administrator must initiate their own elevation.
            if(input.Action=="request" && target!=actor)return null;
            return new(Guid.NewGuid(),target,username,actor,by,input.Action,now);
        }
        if(pending==null || pending.Request!=input.Request || pending.Username!=username)return null;
        if(input.Action=="reject")return new(pending.Request,target,username,actor,by,"reject",now);
        if(input.Action!="approve" || actor==pending.Actor || (pending.Action=="request" && actor==target))return null;
        return new(pending.Request,target,username,actor,by,pending.Action=="request"?"grant":"revoke",now);
    }
    internal static MailEvent? Effective(List<MailEvent> events,Guid id,PermissionEvent? inherited)
    {
        var manual=events.LastOrDefault(e=>e.Target==id && e.Action is "grant" or "revoke");
        if(manual!=null)return manual.Action=="grant"?manual:null;
        return inherited==null?null:new(inherited.Request,id,inherited.Username,inherited.Actor,inherited.Operator,"grant",inherited.At);
    }
    internal static string? WorkspaceDomain(ClaimsPrincipal user, PermissionCenter center, IConfiguration configuration)
    {
        if(!user.IsInRole("PlatformAdmin") || !Guid.TryParse(user.FindFirstValue("sub"),out var id))return null;
        try {
            var issuer=configuration["Authentication:Authority"]?.TrimEnd('/');
            if(string.IsNullOrEmpty(issuer) || MailConfig.Load() is not {} config)return null;
            var grant=Effective(Read(issuer,config.Domain),id,center.Inheritance(id));
            return grant!=null && grant.Username==user.FindFirstValue("preferred_username") ? config.Domain : null;
        } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) {
            return null;
        }
    }
    internal static void Map(RouteGroupBuilder api, RouteGroupBuilder admin)
    {
        static string Realm(IConfiguration c)=>c["Authentication:Authority"]!.TrimEnd('/');
        static long Now()=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        admin.MapGet("/mail-delegations",(ClaimsPrincipal user,IConfiguration c,PermissionCenter center,HttpResponse response)=>{
            response.Headers.CacheControl="no-store";
            if(!Guid.TryParse(user.FindFirstValue("sub"),out var me)||MailConfig.Load() is not {} config)return Results.Forbid();
            var events=Read(Realm(c),config.Domain);
            var inherited=center.InheritedMembers();
            var ids=events.Select(e=>e.Target).Append(me).Concat(inherited.Keys).Distinct();
            return Results.Ok(new {me,entries=ids.Select(id=>{
                var scope=inherited.GetValueOrDefault(id);
                var grant=Effective(events,id,scope);
                return new{id,grant,inherited=grant!=null && Active(events,id)==null && scope!=null,
                    revoked=grant==null && scope!=null,pending=Pending(events,id,Now())};
            }).ToArray(),
                audit=events.TakeLast(100).Reverse()});
        });
        admin.MapPost("/mail-delegations",async (MailDecision input,PermissionCenter center, ClaimsPrincipal user,ConsoleIdentity identity,
            IConfiguration c, ILogger<MailDelegation> log,CancellationToken ct)=>{
            if(!Guid.TryParse(user.FindFirstValue("sub"),out var actor)||MailConfig.Load() is not {} config)return Results.Forbid();
            await Gate.WaitAsync(ct);
            try{
                var by=await identity.PlatformAdminName(actor,ct);
                if(by==null)return Results.Forbid();
                var events=Read(Realm(c),config.Domain);
                var pending=Pending(events,input.Target,Now());
                var scope=center.Inheritance(input.Target);
                string? name=input.Action=="request"?by:pending?.Username??Effective(events,input.Target,scope)?.Username;
                if(name==null)return Results.Conflict();
                var next=Decide(events,input,actor,by,name,Now(),scope);
                if(next==null)return Results.Conflict(new{error="Invalid, expired or duplicate decision"});
                if(next.Action=="grant" && await identity.PlatformAdminName(input.Target,ct)!=name)return Results.Forbid();
                events.Add(next);
                Save(new(Realm(c),config.Domain,events));
                log.LogInformation("Mail admin {Operation} request={Request} subject={Target} actor={Actor}",next.Action,next.Request,next.Target,actor);
                return Results.Ok(new{next.Action});
            }finally{Gate.Release();}
        });
        // The proof is derived from the existing machine credential. Never pass the provisioning token to the browser.
        api.MapPost("/mail-admin/check",async (MailProbe probe,HttpContext ctx,PermissionCenter center,ConsoleIdentity identity,IConfiguration c,
            ILogger<MailDelegation> log,CancellationToken ct)=>{
            ctx.Response.Headers.CacheControl="no-store";
            var config=MailConfig.Load();
            if(config==null || probe.Issuer!=Realm(c) || !CryptographicOperations.FixedTimeEquals(
               Encoding.ASCII.GetBytes(ctx.Request.Headers["X-Mailnora-Proof"].ToString()),
               Encoding.ASCII.GetBytes(Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(config.Token))))))return Results.StatusCode(403);
            var grant=Effective(Read(probe.Issuer,config.Domain),probe.Subject,center.Inheritance(probe.Subject));
            if(grant==null || probe.Issued<=grant.At || probe.Issued>Now()+30 ||
                await identity.PlatformAdminName(probe.Subject,ct)!=grant.Username ||
                Effective(Read(probe.Issuer,config.Domain),probe.Subject,center.Inheritance(probe.Subject))!=grant)return Results.StatusCode(403);
            log.LogInformation("Mail admin access subject={Target} request={Request} issued={Issued}",probe.Subject,grant.Request,probe.Issued);
            ctx.Response.Headers["X-Mailnora-Decision"]="approved";
            if(center.Super(probe.Subject))
                ctx.Response.Headers["X-Mailnora-Scope"]="system";
            return Results.NoContent();
        }).AllowAnonymous();
    }
}
