using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using TrustForge.Api;

internal sealed class SignatureChecks:HttpMessageHandler,ILogger<SignatureSync>,IHttpClientFactory,TrustForge.Core.Security.ISecretResolver
{
    const string Address="xiaowang@example.org";
    readonly MailConfig config=new("example.org",new string('d',64),true);
    readonly Guid actor=Guid.NewGuid(),employee=Guid.NewGuid();
    readonly Queue<int> codes=new();
    readonly List<string> actions=new(),logs=new();
    readonly List<int> delays=new();
    SignatureProfile profile=new("王小明","产品部","产品经理","010-12345678");
    bool frozen,suspended,unbound;
    uint remoteId=123;
    string reply="""{"saved":true,"id":123}""";
    static void Assert(bool ok){if(!ok)throw new InvalidOperationException("Signature check failed");}
    public bool IsEnabled(LogLevel level)=>true;
    public IDisposable? BeginScope<TState>(TState state) where TState:notnull=>null;
    public void Log<TState>(LogLevel l,EventId id,TState state,Exception? error,Func<TState,Exception?,string> render)
        =>logs.Add(render(state,error));
    public HttpClient CreateClient(string name)=>new(this,false);
    public ValueTask<string> ResolveAsync(string name,CancellationToken ct)=>ValueTask.FromResult("fixture");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
    {
        if(req.RequestUri!.Host=="id.example.org"){
            var path=req.RequestUri.AbsolutePath;
            if(path.EndsWith("/token"))return new(HttpStatusCode.OK){Content=JsonContent.Create(new{access_token="fixture"})};
            Assert(req.Method==HttpMethod.Get);
            if(path.EndsWith("/users/"+employee))return new(HttpStatusCode.OK){Content=JsonContent.Create(
                new{id=employee,enabled=true,emailVerified=true,email=Address,username="xiaowang"})};
            Assert(path.EndsWith("/users/"+employee+"/role-mappings/realm/composite"));
            return new(HttpStatusCode.OK){Content=JsonContent.Create(new[]{new{name="tf-access-stalwart"}})};
        }
        var json=(await req.Content!.ReadFromJsonAsync<JsonObject>(ct))!;
        var action=(string)json["action"]!;
        actions.Add(action);
        Assert(req.Method==HttpMethod.Post && req.RequestUri!.AbsoluteUri=="https://mail.example.org/api/mailboxes");
        Assert(req.Headers.Authorization?.ToString()=="Bearer "+config.Token && (string?)json["email"]==Address);
        if(action=="status")Assert(json.Count==2);
        else{
            Assert(action=="signature_profile" && json.Count==4 && json["mailbox_id"]!.GetValue<uint>()==123);
            var fields=json["profile"]!.AsObject();
            Assert(fields.Count==4 && (string?)fields["name"]==profile.Name && (string?)fields["title"]==profile.Title &&
                (string?)fields["department"]==profile.Department && (string?)fields["phone"]==profile.Phone);
        }
        int code=codes.TryDequeue(out var n)?n:200;
        if(code==0)throw new HttpRequestException("Bearer "+config.Token);
        if(code==1)throw new TaskCanceledException(profile.Phone);
        return new((HttpStatusCode)code){Content=code!=200?new StringContent("secret diagnostic "+config.Token):
            action=="status"?JsonContent.Create(new {email=Address,id=remoteId,bound=!unbound,frozen,suspended,quota_mib=1024}):
            new StringContent(reply,System.Text.Encoding.UTF8,"application/json")};
    }

    internal async Task Worker()
    {
        const string realm="https://id.example.org/realms/test";
        if(OperatingSystem.IsWindows() || !File.Exists("/.dockerenv") || !File.Exists("/tmp/trustforge-signature-fixture") ||
            File.Exists(MailConfig.FileName) || Directory.Exists(EnterpriseMail.Root))throw new Exception("Empty disposable container required");
        Directory.CreateDirectory("/etc/trustforge");
        Directory.CreateDirectory(EnterpriseMail.Root);
        File.WriteAllText(MailConfig.FileName,JsonSerializer.Serialize(config));
        File.WriteAllText(Path.Combine(EnterpriseMail.Root,employee.ToString("N")+".json"),
            JsonSerializer.Serialize(new MailLink(employee,realm,Address,123,false)));
        var settings=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
            ["Authentication:Authority"]=realm,["Console:ManagedIdentity"]="true",["Console:UserAdminSecretRef"]="fixture"}).Build();
        ConsoleIdentity Identity()=>new(this,settings,this,Microsoft.Extensions.Logging.Abstractions.NullLogger<ConsoleIdentity>.Instance);
        await using var services=new ServiceCollection().AddScoped(_=>Identity()).BuildServiceProvider();
        using var worker=new SignatureSync(services.GetRequiredService<IServiceScopeFactory>(),this,settings,this);
        var admin=new ClaimsPrincipal(new ClaimsIdentity([new("sub",actor.ToString()),new(ClaimTypes.Role,"PlatformAdmin")],"test"));
        var edit=new SignatureEdit(Address,123,true,profile);
        var ctx=new DefaultHttpContext();
        var response=await worker.Edit(employee,edit,admin,Identity(),ctx.Response,default);
        Assert(((IStatusCodeHttpResult)response).StatusCode==204);
        worker.Request(employee,actor.ToString());
        worker.Request(Guid.Empty,actor.ToString());
        await worker.StartAsync(default);
        for(int i=0;i<100 && SignatureSync.State(employee)!="sigSaved";i++)await Task.Delay(25);
        await worker.StopAsync(default);
        Assert(SignatureSync.State(employee)=="sigSaved");
        Assert(string.Join(",",actions)=="status,signature_profile");
        var path=Directory.GetFiles(EnterpriseMail.Root,"*.signature").Single();
        Assert(File.GetUnixFileMode(path)==(UnixFileMode.UserRead|UnixFileMode.UserWrite));
        Assert(logs.All(l=>!l.Contains(profile.Phone) && !l.Contains(config.Token)));
        Assert(logs.Any(l=>l.Contains("sigSaved") && l.Contains(actor.ToString())));
        Console.WriteLine("PASS Linux worker persistence, authorization, per-mailbox coalescing and file mode");
    }
    public async Task Verify()
    {
        var link=new MailLink(employee,"issuer",Address,123,false);
        var user=new MailEmployee(employee,"xiaowang",Address,true,true);
        var src=new SignatureSource(employee,"issuer",Address,123,profile,actor);
        using var http=new HttpClient(this);
        var api=new MailnoraClient(http,config);
        async Task Expect(string result,string sequence,params int[] responses)
        {
            actions.Clear(); delays.Clear(); codes.Clear();
            foreach(var n in responses)codes.Enqueue(n);
            var actual=await SignatureSync.Send(src,"issuer",config,api,()=>Task.FromResult<(MailLink?,MailEmployee?)>((link,user)),
                default,(ms,ct)=>{delays.Add(ms);return Task.CompletedTask;});
            SignatureSync.Audit(this,actor.ToString(),Address,actual);
            if(actual!=result || string.Join(',',actions)!=sequence)throw new Exception(result+" got "+actual+" "+string.Join(',',actions));
        }
        const string both="status,signature_profile";
        await Expect("sigSaved",both);
        await Expect("sigMissing","status",404);
        await Expect("sigMissing",both,200,404);
        await Expect("sigConflict",both,200,409);
        await Expect("sigInvalid",both,200,400);
        await Expect("sigForbidden","status",403);
        await Expect("sigSaved",both+",status,"+both,200,503,0,200,200);
        Assert(delays.SequenceEqual(new[]{500,1000}));
        await Expect("sigRetry","status,status,status",1,503,503);
        Assert(delays.Count==2);
        actions.Clear();
        codes.Enqueue(503);
        var calls=0;
        var stale=await SignatureSync.Send(src,"issuer",config,api,
            ()=>Task.FromResult<(MailLink?,MailEmployee?)>((link,++calls==1?user:user with{Authorized=false})),
            default,(_,_)=>Task.CompletedTask);
        Assert(stale=="sigReview" && actions.SequenceEqual(new[]{"status"}));
        actions.Clear();
        var broken=await SignatureSync.Send(src,"issuer",config,api,
            ()=>throw new IOException("private source "+profile.Phone),default);
        Assert(broken=="sigFailed" && actions.Count==0);
        reply="""{"saved":false,"id":123}""";
        await Expect("sigFailed",both);
        reply="""{"saved":true,"id":"123"}""";
        await Expect("sigConflict",both);
        reply="""{"saved":true,"id":456}""";
        await Expect("sigConflict",both);
        reply="""{"saved":true,"id":123}""";
        remoteId=456;await Expect("sigConflict","status");remoteId=123;
        frozen=true;await Expect("sigConflict","status");frozen=false;
        suspended=true;await Expect("sigConflict","status");suspended=false;
        unbound=true;await Expect("sigUnbound","status");unbound=false;
        user=user with{Username="renamed"};await Expect("sigSaved",both);
        user=user with{Email="renamed@example.org"};await Expect("sigReview","");
        user=user with{Email=Address,Authorized=false};await Expect("sigReview","");
        user=user with{Authorized=true,Verified=false};await Expect("sigReview","");
        user=user with{Verified=true,Id=Guid.NewGuid()};await Expect("sigReview","");
        user=user with{Id=employee};
        Assert(!SignatureSync.Owns(src,null,user,"issuer"));
        Assert(!SignatureSync.Owns(src,link with{Frozen=true},user,"issuer"));
        Assert(!SignatureSync.Owns(src,link with{Account=999},user,"issuer"));
        Assert(!SignatureSync.Owns(src,link,user,"other"));
        Assert(!SignatureSync.Owns(src with{ApprovedBy=Guid.Empty},link,user,"issuer"));
        Assert(!SignatureSync.Owns(src,link,null,"issuer"));
        var who=new ClaimsPrincipal(new ClaimsIdentity([new("sub",actor.ToString())],"test"));
        Assert(!SignatureSync.CanEdit(who,employee,out _));
        ((ClaimsIdentity)who.Identity!).AddClaim(new(ClaimTypes.Role,"PlatformAdmin"));
        Assert(SignatureSync.CanEdit(who,employee,out _) && !SignatureSync.CanEdit(who,actor,out _));
        foreach(var text in new[]{null,"bad\r","bad\u0080",new string('人',86),new string('x',257)}){
            src=src with{Profile=profile with{Title=text!}};await Expect("sigSource","");
        }
        var partial=JsonSerializer.Deserialize<SignatureProfile>("""{"Name":"a","Department":"b","Title":"c"}""");
        Assert(!partial!.Valid());
        Assert((profile with{Name=new string('人',85)+"x"}).Valid());
        Assert(logs.All(l=>l.Contains(Address)&&l.Contains(actor.ToString())&&l.Contains("time=")&&l.Contains("result=")&&
            !new[]{"Bearer","Authorization",config.Token,profile.Name,profile.Title,profile.Department,profile.Phone}.Any(l.Contains)));
        profile=new("","","","");src=src with{Profile=profile};
        await Expect("sigSaved",both);
        Console.WriteLine("PASS signature payload, consent, status, retries, rename, freeze, reused mailbox, validation, isolation, log redaction");
    }
}
