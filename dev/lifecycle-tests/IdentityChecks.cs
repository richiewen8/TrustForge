using System.Text.Json;
using TrustForge.Api;
using TrustForge.Core.Security;
using Microsoft.Extensions.Logging.Abstractions;

sealed class IdentityChecks : HttpMessageHandler, IHttpClientFactory, ISecretResolver
{
    readonly Guid id=Guid.NewGuid();
    readonly Guid first=Guid.NewGuid(),second=Guid.NewGuid();
    bool deleted;
    int joins;
    string? initial;
    string scenario="";
    public HttpClient CreateClient(string name)=>new(this,false);
    public ValueTask<string> ResolveAsync(string name,CancellationToken ct)=>ValueTask.FromResult("fixture");

    public async Task Verify()
    {
        var mail=new MailSettings(false,"mail.corp.test",465,"sender","fixture","sender@corp.test","ops@corp.test,it@corp.test",false);
        if(!AdminMail.Valid(mail) || AdminMail.Valid(mail with {Recipients="bad"}) || AdminMail.Valid(mail with {Port=80}) ||
            AdminMail.Valid(mail with {Host="http://mail.corp.test"}) || AdminMail.Valid(mail with {Password="secret\n"}))
            throw new Exception("Invalid mail validation");
        Console.WriteLine("PASS SMTP validation");
        var changed = JsonSerializer.SerializeToElement(new { requiredActions = Array.Empty<string>() });
        var temporary = JsonSerializer.SerializeToElement(new { requiredActions = new[] { "UPDATE_PASSWORD" } });
        if (!ConsoleIdentity.OnboardingComplete(changed, true) || ConsoleIdentity.OnboardingComplete(changed, false) ||
            ConsoleIdentity.OnboardingComplete(temporary, true) || ConsoleIdentity.OnboardingComplete(JsonSerializer.SerializeToElement(new {}), true))
            throw new Exception("Invalid onboarding completion state");
        var cfg=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{
            ["Authentication:Authority"]="https://example.test/realms/test",
            ["Console:ManagedIdentity"]="true",["Console:UserAdminSecretRef"]="fixture"}).Build();
        ConsoleIdentity Client()=>new(this,cfg,this,NullLogger<ConsoleIdentity>.Instance);
        var only=new {name="tf-access-stalwart",composite=false};
        var extra=new {name="PlatformAdmin",composite=false};
        if(!ConsoleIdentity.MailOnly(JsonSerializer.SerializeToElement(new{realmMappings=new[]{only}})) ||
            ConsoleIdentity.MailOnly(JsonSerializer.SerializeToElement(new{realmMappings=new[]{only,extra}})) ||
            ConsoleIdentity.MailOnly(JsonSerializer.SerializeToElement(new{realmMappings=new[]{only},clientMappings=new {admin=true}})))
            throw new Exception("Unsafe default mailbox membership");
        async Task<string> Ensure()=>await Client().EnsureMail(id,first,"xiaoming","xiaoming@example.test",default);
        scenario="mailLost";
        if(await Ensure()!="repaired" || joins!=1 || await Ensure()!="confirmed" || joins!=1)
            throw new Exception("Missing or duplicate compensation");
        scenario="mailFailure";
        if(await Ensure()!="unconfirmed" || joins!=3)throw new Exception("Retry bound");
        scenario="mailWrong";
        if(await Ensure()!="review" || joins!=3)throw new Exception("Unsafe membership");
        scenario="";
        Console.WriteLine("PASS mail membership, effective role, compensation, timeouts, group isolation");
        var result=await Client().CreateAsync(new("xiaoming","none","xiaoming@example.test"),default);
        if (JsonSerializer.SerializeToElement(((IValueHttpResult)result).Value).GetProperty("temporaryPassword").GetString()!=initial)
            throw new Exception("Password mismatch");
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString());
        try{
            var center=new PermissionCenter(cfg,NullLogger<PermissionCenter>.Instance,path);
            DefaultHttpContext Context(Guid subject,string role)=>new(){User=new(new System.Security.Claims.ClaimsIdentity(
                [new("sub",subject.ToString()),new("role",role)],"test","name","role"))};
            var admin=Context(first,"PlatformAdmin");var peer=Context(second,"PlatformAdmin");
            async Task Grant(Guid target,string role){
                if(await center.Decide(new("request",default,target,role,true),admin.User,Client(),default) is not Microsoft.AspNetCore.Http.HttpResults.NoContent)
                    throw new Exception("request");
                var req=JsonSerializer.Deserialize<PermissionEvent[]>(JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("Events"))!.Last();
                var cmd=new PermissionCommand("approve",req.Request,target,role,true);
                if(await center.Decide(cmd,admin.User,Client(),default) is not Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult ||
                   await center.Decide(cmd,peer.User,Client(),default) is not Microsoft.AspNetCore.Http.HttpResults.NoContent)throw new Exception("review");
            }
            await Grant(first,"SuperAdmin");
            await center.Enrich(admin,Client());
            if(!admin.User.IsInRole("SuperAdmin") || !admin.User.IsInRole("DnsAdmin"))throw new Exception("inheritance");
            if(await center.Reset(id,"xiaoming",Context(second,"Employee").User,Client(),peer.Response,default) is not Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult ||
               await center.Reset(id,"xiaoming",peer.User,Client(),peer.Response,default) is not IValueHttpResult ||
               await center.Reset(id,"xiaoming",admin.User,Client(),admin.Response,default) is not IValueHttpResult ||
               !center.ResetStarted(id) || File.ReadAllText(path).Contains(initial!))throw new Exception("reset or audit");
            await Grant(id,"MailboxAdmin");
            var app=Context(id,"SuperAdmin");await center.Enrich(app,Client());
            if(!app.User.IsInRole("MailboxAdmin") || app.User.IsInRole("DnsAdmin") || app.User.IsInRole("SuperAdmin"))throw new Exception("isolation");
            Console.WriteLine("PASS permission journal, real decision path, claims, password reset audit redaction");
        }finally{File.Delete(path);}
        scenario="changed";
        var reset=await Client().ResetEmployee(id,"xiaoming",default);
        if(reset==null || reset!=initial || await Client().ResetEmployee(id,"other",default)!=null)throw new Exception("Employee reset failed");
        scenario="admin";
        if(await Client().ResetEmployee(id,"xiaoming",default)!=null)throw new Exception("Privileged reset");
        Console.WriteLine("PASS temporary password reset, identity mismatch and protected account");
        scenario="attest";
        var identity=Client();
        var employee=await identity.MailEmployeeAsync(id,default);
        if(employee is not {Authorized:true,Verified:false} || !(await identity.VerifyEmployeeAsync(employee,default)).Verified)
            throw new Exception("Email attestation failed");
        scenario="";
        Console.WriteLine("PASS verified corporate address and effective role");
        var actor = Guid.NewGuid().ToString();
        if(await Client().ReissueAsync(id,"xiaoming",id.ToString(),default) is not Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult)
            throw new Exception("Self reissue");
        foreach(var state in new[]{"changed","disabled","temporary"})
        {
            scenario=state;
            var before=initial;
            var response=await Client().ReissueAsync(id,"xiaoming",actor,default);
            if (state=="temporary"){
                if(initial==before || JsonSerializer.SerializeToElement(((IValueHttpResult)response).Value).GetProperty("temporaryPassword").GetString()!=initial)
                    throw new Exception("Reissue failed");
            } else if (initial!=before || response is not IStatusCodeHttpResult {StatusCode:409}) throw new Exception("Reissue guard");
        }
        Console.WriteLine("PASS onboarding password reissue");
        foreach(var state in new[]{"enabled","admin","group","self","wrong","disabled"})
        {
            scenario=state;
            var r=await Client().ManageAccountAsync(id,state=="wrong"?"wrong":"xiaoming",null,true,state=="self"?id.ToString():actor,default);
            if(deleted!=(state=="disabled") || deleted!=(r is IStatusCodeHttpResult {StatusCode:204}))throw new Exception("Delete guard "+state);
        }
        deleted=false;
        scenario="enabled";
        if(await Client().ManageAccountAsync(id,"xiaoming","new-login",false,actor,default) is not IStatusCodeHttpResult {StatusCode:204})throw new Exception("Rename");
        Console.WriteLine("PASS account rename and removal guards");
        foreach(var test in new[]{"members","children","roles","default","reserved","external","empty"})
        {
            scenario=test;
            var response=await Client().RemoveTeamAsync(id,"test",Guid.NewGuid().ToString(),default);
            if(deleted!=(test=="empty")||deleted!=(response is IStatusCodeHttpResult {StatusCode:204}))
                throw new Exception("Deletion guard "+test);
        }
        Console.WriteLine("PASS temporary password and group deletion guards");
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var path=request.RequestUri!.AbsolutePath;
        if(scenario.StartsWith("mail") && !path.EndsWith("/token")){
            HttpResponseMessage Reply(object value)=>new(){Content=JsonContent.Create(value)};
            if(path.EndsWith("/users/"+id))return Reply(new{id,username="xiaoming",email="xiaoming@example.test",enabled=true});
            if(path.EndsWith("/realm/composite"))return Reply(scenario=="mailDone"?new[]{new{name="tf-access-stalwart"}}:[]);
            if(path.EndsWith("/users/"+id+"/groups"))return Reply(scenario=="mailDone"?new[]{new{id=first}}:[]);
            if(path.EndsWith("/groups"))return Reply(new[]{new{id=first,name="tf-stalwart",path="/tf-stalwart",attributes=new{trustforgeManaged=new[]{"v1"}}}});
            if(path.EndsWith("/role-mappings"))return Reply(new{realmMappings=new[]{new{name=scenario=="mailWrong"?"PlatformAdmin":"tf-access-stalwart",composite=false}}});
            if(request.Method==HttpMethod.Put && path.EndsWith("/users/"+id+"/groups/"+first)){
                joins++;
                if(scenario=="mailFailure")return new(System.Net.HttpStatusCode.ServiceUnavailable);
                scenario="mailDone";
                throw new HttpRequestException("Lost response after commit");
            }
            throw new Exception(path);
        }
        foreach(var admin in new[]{first,second}){
            if(path.EndsWith("/users/"+admin))return new(){Content=JsonContent.Create(new{id=admin,username=admin.ToString(),enabled=true})};
            if(path.EndsWith("/users/"+admin+"/role-mappings/realm/composite"))return new(){Content=JsonContent.Create(new[]{new{name="PlatformAdmin"}})};
        }
        if(path.EndsWith("/users/"+id+"/role-mappings/realm/composite"))return new(){Content=JsonContent.Create(scenario=="admin"?new[]{new{name="PlatformAdmin"}}:scenario is "attest" or "verified"?new[]{new{name="tf-access-stalwart"}}:[])};
        if(path.EndsWith("/users/"+id+"/groups"))return new(){Content=JsonContent.Create(scenario=="group"?new[]{new{id}}:[])};
        if(path.EndsWith("/users/"+id) && request.Method==HttpMethod.Delete){deleted=true;return new();}
        if(path.EndsWith("/users/"+id) && request.Method==HttpMethod.Put){
            var update=await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            if(scenario=="attest" && update.EnumerateObject().Count()==2 && update.GetProperty("emailVerified").GetBoolean() &&
                update.GetProperty("email").GetString()=="xiaoming@example.test"){scenario="verified";return new();}
            if(update.EnumerateObject().Count()!=1 || update.GetProperty("username").GetString()!="new-login")throw new Exception("Unexpected update");
            scenario="renamed";return new();
        }
        if(path.EndsWith("/users/"+id))
            return new(){Content=JsonContent.Create(new{id,email="xiaoming@example.test",emailVerified=scenario=="verified",username=scenario=="renamed"?"new-login":"xiaoming",enabled=scenario is not ("disabled" or "admin" or "group" or "wrong"),requiredActions=scenario=="changed"?Array.Empty<string>():new[]{"UPDATE_PASSWORD"}})};
        if(path.EndsWith("/users/"+id+"/logout") && request.Method==HttpMethod.Post)return new();
        if(path.EndsWith("/users/"+id+"/reset-password")){
            var body=await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            if(request.Method!=HttpMethod.Put || !body.GetProperty("temporary").GetBoolean())throw new Exception("Bad reset");
            initial=body.GetProperty("value").GetString();
            return new(System.Net.HttpStatusCode.NoContent);
        }
        if(path.EndsWith("/users")){
            var body=await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            if(body.GetProperty("requiredActions")[0].GetString()!="UPDATE_PASSWORD")throw new Exception("Missing password change");
            if(body.GetProperty("emailVerified").GetBoolean()) throw new Exception("Unconfirmed email");
            var credential=body.GetProperty("credentials")[0];
            initial=credential.GetProperty("value").GetString();
            if(!credential.GetProperty("temporary").GetBoolean()||initial?.Length!=24||
                !initial.Any(char.IsUpper)||!initial.Any(char.IsLower)||!initial.Any(char.IsDigit)||
                initial.All(char.IsLetterOrDigit))throw new Exception("Invalid temporary credential");
            return new();
        }
        if(request.Method==HttpMethod.Delete){
            if(!path.EndsWith("/groups/"+id))throw new Exception("Unexpected delete");
            deleted=true;
            return new();
        }
        object data=path.Split('/').Last() switch {
            "token"=>new {access_token="fixture"},
            "default-groups"=>scenario=="default"?new[]{new{id}}:[],
            "members" or "children"=>path.EndsWith("/"+scenario)?new[]{new{id}}:[],
            "role-mappings"=>new {realmMappings=scenario=="roles"?new[]{"role"}:[]},
            _=>new {name=scenario=="reserved"?"tf-nextcloud":"tf-test",path=scenario=="reserved"?"/tf-nextcloud":"/tf-test",
                attributes=new {trustforgeManaged=new[]{scenario=="external"?"other":"v1"}}}
        };
        return new(){Content=JsonContent.Create(data)};
    }
}
