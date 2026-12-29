using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TrustForge.Api;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record SignatureProfile(string Name,string Department,string Title,string Phone)
{
    static readonly UTF8Encoding Utf8 = new(false,true);
    internal bool Valid()
    {
        try {
            return new[]{Name,Department,Title,Phone}.All(v=>v!=null && !v.Any(char.IsControl) && Utf8.GetByteCount(v)<=256);
        }catch(EncoderFallbackException){return false;}
    }
    public override string ToString()=>"[private office profile]";
}

internal sealed record SignatureEdit(string Email,uint? MailboxId,bool Approved,SignatureProfile? Profile);
internal sealed record SignatureSource(Guid Subject,string Issuer,string Email,uint MailboxId,SignatureProfile Profile,
    Guid ApprovedBy,string Result="sigQueued",DateTimeOffset? Updated=null);

internal sealed class SignatureSync(IServiceScopeFactory scopes,IHttpClientFactory clients,IConfiguration settings,
    ILogger<SignatureSync> log):BackgroundService
{
    private readonly string issuer=settings["Authentication:Authority"]?.TrimEnd('/')??"";
    private static string FileFor(Guid id)=>Path.Combine(EnterpriseMail.Root,id.ToString("N")+".signature");
    private static SignatureSource Read(Guid id)=>JsonSerializer.Deserialize<SignatureSource>(File.ReadAllBytes(FileFor(id)))!;
    private static void Store(SignatureSource s)
    {
        if(OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
        var path=FileFor(s.Subject);
        var tmp=path+"."+Guid.NewGuid().ToString("N");
        try{
            using(var f=new FileStream(tmp,new FileStreamOptions{Access=FileAccess.Write,Mode=FileMode.CreateNew,
                UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite})){
                JsonSerializer.Serialize(f,s);
                f.Flush(true);
            }
            File.Move(tmp,path,true);
        }finally{ File.Delete(tmp); }
    }
    internal static string? State(Guid id)
    {
        if(!File.Exists(FileFor(id)))return null;
        try {
            var source=Read(id);
            return source.Subject==id && source.Profile?.Valid()==true ? source.Result : "sigSource";
        }catch{return "sigSource";}
    }
    internal static bool Owns(SignatureSource s,MailLink? link,MailEmployee? employee,string realm)=>
        s.Subject!=Guid.Empty && s.ApprovedBy!=Guid.Empty && s.ApprovedBy!=s.Subject && realm.Length>0 &&
        s.Issuer==realm && link is {Frozen:false} && link.Subject==s.Subject && link.Issuer==realm &&
        link.Email==s.Email && link.Account==s.MailboxId && employee is {Verified:true,Authorized:true} &&
        employee.Id==s.Subject && employee.Email==s.Email;

    // Recheck the immutable link and live permissions on every attempt, including after backoff.
    internal static async Task<string> Send(SignatureSource s,string realm,MailConfig cfg,MailnoraClient api,
        Func<Task<(MailLink?,MailEmployee?)>> lookup,CancellationToken ct,Func<int,CancellationToken,Task>? wait=null)
    {
        if(s.Profile?.Valid()!=true)return "sigSource";
        for(int attempt=0;;attempt++){
            ct.ThrowIfCancellationRequested();
            try{
                var name=EnterpriseMail.Local(s.Email,cfg.Domain);
                var (link,user)=await lookup();
                if(!Owns(s,link,user,realm))return "sigReview";
                var box=await api.Find(name,ct,signatureCheck:true);
                if(box==null)return "sigMissing";
                if(box.Id!=s.MailboxId || box.Frozen || box.Suspended)return "sigConflict";
                if(!box.Bound)return "sigUnbound";
                await api.SaveSignature(name,box.Id,s.Profile,ct);
                return "sigSaved";
            }
            catch(Exception ex) when(!ct.IsCancellationRequested){
                if(ex is HttpRequestException {StatusCode:null or System.Net.HttpStatusCode.ServiceUnavailable}
                    or OperationCanceledException or MailProblem {Message:"sigRetry"}){
                    if(attempt>=2)return "sigRetry";
                    await (wait??Task.Delay)(500<<attempt,ct);
                    continue;
                }
                return ex switch{
                    MailProblem {Message:"sigMissing" or "sigConflict" or "sigInvalid" or "sigForbidden"} p=>p.Message,
                    MailProblem {Message:"changed" or "address"}=>"sigReview",
                    _=>"sigFailed"
                };
            }
        }
    }

    private readonly SemaphoreSlim signal=new(0,1), write=new(1);
    private readonly ConcurrentDictionary<Guid,(string Actor,bool Force)> queue=new();
    internal void Request(Guid id,string actor,bool force=true)
    {
        if(id!=Guid.Empty && !File.Exists(FileFor(id)))return;
        queue.AddOrUpdate(id,(actor,force),(_,old)=>old.Force && !force?old:(actor,force));
        try{signal.Release();}catch(SemaphoreFullException){}
    }
    internal static void Audit(ILogger logger,string actor,string email,string result)=>
        logger.LogInformation("Mail signature time={Time} actor={Actor} email={Email} result={Result}",
            DateTimeOffset.UtcNow,actor,email,result);

    private async Task Process(Guid id,string actor,bool force,HashSet<string> seen,CancellationToken ct)
    {
        await write.WaitAsync(ct);
        try{
            var s=Read(id);
            if(s.Subject!=id || s.Profile?.Valid()!=true)throw new InvalidDataException();
            if(!seen.Add(s.Email))return;
            // Explicitly require renewed approval after conflict. No repeated retries after exhaustion.
            if(s.Result is "sigReview" or "sigConflict" ||
               !force && s.Result is not ("sigQueued" or "sigMissing" or "sigUnbound"))return;
            var config=MailConfig.Load();
            if(config==null)return;
            using var http=clients.CreateClient("Mailnora");
            var outcome=await Send(s,issuer,config,new(http,config),async ()=>{
                var links=EnterpriseMail.Links();
                if(links.Values.Count(x=>x.Email==s.Email || x.Account==s.MailboxId)!=1)return (null,null);
                using var scope=scopes.CreateScope();
                return (links.GetValueOrDefault(id),await scope.ServiceProvider.GetRequiredService<ConsoleIdentity>().MailEmployeeAsync(id,ct));
            },ct);
            Audit(log,actor,s.Email,outcome);
            Store(s with{Result=outcome,Updated=DateTimeOffset.UtcNow});
        }catch(Exception) when(!ct.IsCancellationRequested){
            string email;
            try{email=EnterpriseMail.Links().GetValueOrDefault(id)?.Email??"unknown";}
            catch{email="unknown";}
            Audit(log,actor,email,"sigSource");
        }finally{write.Release();}
    }
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var due=DateTimeOffset.MinValue;
        while(!ct.IsCancellationRequested){
            try{
                var tasks=new Dictionary<Guid,(string Actor,bool Force)>();
                foreach(var id in queue.Keys)if(queue.TryRemove(id,out var who))tasks[id]=who;
                var manual=tasks.Remove(Guid.Empty,out var all);
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var entry in tasks)await Process(entry.Key,entry.Value.Actor,manual||entry.Value.Force,seen,ct);
                if(manual || DateTimeOffset.UtcNow>=due){
                    due=DateTimeOffset.UtcNow.AddMinutes(5);
                    if(Directory.Exists(EnterpriseMail.Root))
                        foreach(var path in Directory.EnumerateFiles(EnterpriseMail.Root,"*.signature"))
                            if(Guid.TryParseExact(Path.GetFileNameWithoutExtension(path),"N",out var id) && !tasks.ContainsKey(id))
                                await Process(id,manual?all.Actor:"system",manual,seen,ct);
                }
            }catch(Exception) when(!ct.IsCancellationRequested){log.LogWarning("Mail signature source unavailable");}
            var remaining=due-DateTimeOffset.UtcNow;
            await signal.WaitAsync(TimeSpan.FromSeconds(Math.Clamp(remaining.TotalSeconds,1,300)),ct);
        }
    }

    internal static bool CanEdit(ClaimsPrincipal user,Guid id,out Guid actor)=>
        Guid.TryParse(user.FindFirstValue("sub"),out actor) && actor!=Guid.Empty && actor!=id &&
        user.Identity?.IsAuthenticated==true && user.IsInRole("PlatformAdmin");

    internal async Task<IResult> Edit(Guid id,SignatureEdit? body,ClaimsPrincipal user,ConsoleIdentity identity,
        HttpResponse response,CancellationToken ct)
    {
        response.Headers.CacheControl="no-store";
        if(!CanEdit(user,id,out var actor))return Results.Forbid();
        await write.WaitAsync(ct);
        try{
            var link=EnterpriseMail.Links().GetValueOrDefault(id);
            if(link==null || link.Subject!=id || link.Issuer!=issuer)return Results.Conflict(new{error="sigReview"});
            if(body==null){
                if(!File.Exists(FileFor(id)))return Results.Ok(new {approved=false});
                var existing=Read(id);
                if(existing.Subject!=id || existing.Issuer!=issuer || existing.Email!=link.Email || existing.MailboxId!=link.Account ||
                   existing.Profile?.Valid()!=true)return Results.Conflict(new{error="sigSource"});
                return Results.Ok(new {approved=true,existing.Profile});
            }
            if(body.Email!=link.Email)return Results.Conflict(new{error="sigReview"});
            if(!body.Approved && body.Profile==null){
                File.Delete(FileFor(id));
                Audit(log,actor.ToString(),link.Email,"disabled");
                return Results.NoContent();
            }
            if(body.MailboxId!=link.Account)return Results.Conflict(new{error="sigReview"});
            if(!body.Approved || body.Profile?.Valid()!=true)return Results.BadRequest(new{error="sigInvalid"});
            var source=new SignatureSource(id,issuer,link.Email,link.Account,body.Profile,actor);
            if(!Owns(source,link,await identity.MailEmployeeAsync(id,ct),issuer))return Results.Conflict(new{error="sigReview"});
            Store(source);
            Audit(log,actor.ToString(),link.Email,"sigQueued");
            Request(id,actor.ToString());
            return Results.NoContent();
        }finally{write.Release();}
    }
}
