using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using TrustForge.Api;

internal sealed class EnterpriseMailChecks : HttpMessageHandler
{
    JsonObject? account;

    int writes;
    bool reject;

    static void Check(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Mailnora contract failed");
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Check(req.RequestUri!.GetLeftPart(UriPartial.Authority)=="https://mail.corp.test");
        HttpResponseMessage Reply(object body,HttpStatusCode code=HttpStatusCode.OK)=>new(code){Content=JsonContent.Create(body)};
        if(req.RequestUri.AbsolutePath=="/api/sso"){
            Check(req.Headers.Authorization==null);
            return Reply(new {issuer="issuer",client_id="tf-mailnora"});
        }
        Check(req.RequestUri.AbsolutePath=="/api/mailboxes" && req.Method==HttpMethod.Post);
        Check(req.Headers.Authorization?.ToString()=="Bearer "+new string('a',64));
        var body=await req.Content!.ReadFromJsonAsync<JsonObject>(ct);
        var email=(string)body!["email"]!;
        if(email.StartsWith("tf-probe-"))return Reply(new {error="not_found"},HttpStatusCode.NotFound);
        Check(email=="alice@corp.test");
        switch((string?)body["action"]){
            case "status":return account==null?Reply(new {error="not_found"},HttpStatusCode.NotFound):Reply(account);
            case "create":
                Check(account==null);
                writes++;
                account=new JsonObject {["id"]=7,["email"]=email,["quota_mib"]=5120,["frozen"]=false,["bound"]=false,["suspended"]=false};
                return Reply(new {created=true,id=7});
            case "freeze":
                if(reject)return Reply(new {error="conflict"},HttpStatusCode.Conflict);
                account!["frozen"]=true;break;
            case "restore":account!["frozen"]=false;break;
            case "quota":account!["quota_mib"]=(int)body["quota_mib"]!;break;
            default:throw new Exception();
        }
        return Reply(new {ok=true});
    }

    internal async Task Verify()
    {
        var cfg=new MailConfig("corp.test",new string('a',64),false);
        var client=new MailnoraClient(new HttpClient(this),cfg);
        await client.Check("issuer",default);
        var links=new Dictionary<Guid,MailLink>();
        var user=new MailEmployee(Guid.NewGuid(),"alice","alice@corp.test",true,true);
        Task<MailRow> Apply(MailEmployee u,string? action=null,int quota=0)=>
            EnterpriseMail.Apply(cfg,client,u,links,"issuer",action==null?null:new MailAction(action,user.Email,quota,action=="create"?null:7u),_=>{},default);
        async Task Deny(Task operation,string code)
        {
            try { await operation;throw new Exception("Allowed "+code); }
            catch(MailProblem p) when(p.Message==code){}
        }
        Task VerifyAddress(string name,string email)=>EnterpriseMail.CheckAddress(cfg,client,name,email,links.Values,default);
        await VerifyAddress("alice",user.Email);
        await Deny(VerifyAddress("bob",user.Email),"address");
        await Deny(VerifyAddress("alice","alice@other.test"),"address");
        await Deny(VerifyAddress("admin","admin@corp.test"),"address");
        await Deny(Apply(user with {Verified=false}),"unverified");
        await Deny(Apply(user with {Authorized=false}),"access");
        Check((await Apply(user)).State=="missing" && writes==0);
        Check((await Apply(user,"create")).Limit==5120);
        Check((await Apply(user)).Linked && writes==1);
        await Deny(Apply(user with {Id=Guid.NewGuid()}),"conflict");
        await Deny(Apply(user with {Email="bob@corp.test"}),"changed");
        await Deny(Apply(user,"quota",0),"quota");
        Check((await Apply(user,"quota",20)).Limit==20);
        reject=true;
        await Deny(Apply(user with {Authorized=false}),"changed");
        Check(links[user.Id].Frozen);
        reject=false;
        Check((await Apply(user with {Authorized=false})).State=="frozen");
        Check((await Apply(user)).State=="frozen");
        await Deny(Apply(user with {Authorized=false},"restore"),"access");
        Check((await Apply(user,"restore")).State=="linked");
        links.Clear();
        await Deny(VerifyAddress("alice",user.Email),"conflict");
        Check((await Apply(user)).State=="existing" && links.Count==0);
        Check((await Apply(user,"bind")).Linked);
        Check((await Apply(user,"freeze")).State=="frozen");
        account!["id"]=8;
        await Deny(Apply(user,"restore"),"changed");
        links.Clear();
        account=null;
        cfg=cfg with {Automatic=true};
        Check((await Apply(user)).Linked && writes==2);
        account!["bound"]=true;
        Check((await Apply(user)).Bound && writes==2);
        Console.WriteLine("PASS Mailnora restricted provisioning, attestation, linking, quota and freeze");
    }
}
