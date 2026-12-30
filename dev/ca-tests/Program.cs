using System.Security.Claims;
using System.Text.Json;
using TrustForge.Api;
using static TrustForge.Api.CaLifecycle;

if(args is ["--windows",var scenario,var packageDirectory])
{
    await WindowsInstall.Verify(scenario,packageDirectory);
    return;
}

var folder=Path.Combine(Path.GetTempPath(),"trustforge-ca-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(Path.Combine(folder,"queue"));
Directory.SetCurrentDirectory(folder);
var digest=new string('a',64);
using var logs=LoggerFactory.Create(_=>{});
long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
void StateFile(string phase)
{
    File.WriteAllText("status.json",JsonSerializer.Serialize(new {
        phase,digest,candidate=digest,counter=1,published=now-1,pin=digest,updated=now
    }));
}
IResult Admin(string sub,string action,string value)=>Submit(new(action,value),
    new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("sub",sub)},"test")),logs,new DefaultHttpContext().Response);
void Expect(IResult result,int status)
{
    if((result as IStatusCodeHttpResult)?.StatusCode!=status) throw new Exception("Expected "+status+" got "+result);
}
{
    using var key=System.Security.Cryptography.RSA.Create(3072);
    var pem=key.ExportSubjectPublicKeyInfoPem()+"\n";
    var sha=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(pem)));
    var request=new FirstPinRequest(pem,sha,digest,digest);
    var user=new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub","admin"),new Claim(ClaimTypes.Role,"SuperAdmin")],"test"));
    File.WriteAllText("status.json",JsonSerializer.Serialize(new {phase="idle",counter=0,pin="",current=digest,setupStatus="unbound"}));
    if(FirstPin(request,new ClaimsPrincipal(),logs) is not Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult)throw new Exception();
    Expect(FirstPin(request with {Fingerprint="wrong"},user,logs),400);
    Expect(FirstPin(request with {Pem="-----BEGIN PRIVATE KEY-----"},user,logs),400);
    Expect(FirstPin(request,user,logs),200);
    Expect(FirstPin(request,user,logs),409);
    File.Delete("queue/first-pin.json");
    StateFile("publish");
    Expect(FirstPin(request,user,logs),409);
}
StateFile("publish");
Expect(Admin("a","approve","publish-"+new string('b',64)),409);
Expect(Admin("a","approve","publish-"+digest),200);
Expect(Admin("a","approve","publish-"+digest),409);
if(File.Exists("queue/publish-"+digest)) throw new Exception("Single voter");
Expect(Admin("b","approve","publish-"+digest),200);
if(!File.Exists("queue/publish-"+digest)) throw new Exception("No signal");
StateFile("activate");
Expect(Admin("a","approve","activate-"+digest),409);
var token=JsonSerializer.SerializeToElement(((IValueHttpResult)Admin("a","enroll","pc")).Value).GetProperty("token").GetString();
Expect(Admin("a","approve","activate-"+digest),409);
var req=new DefaultHttpContext().Request;
AgentReport report=new("installed",digest,1);
Expect(Report(report,req),401);
var net=new NetworkReport("windows","secondary",false,true,false,false,"");
Expect(Network(net,req,req.HttpContext.Response),401);
req.Headers.Authorization="Device "+token;
var id=JsonSerializer.SerializeToElement(((IValueHttpResult)Status()).Value).GetProperty("devices")[0].GetProperty("id").GetString()!;
Expect(Admin("a","diagnose",id),200);
Expect(Network(net,req,req.HttpContext.Response),202);
var ticket=req.HttpContext.Response.Headers["X-TrustForge-Diagnostic"].ToString();
Expect(Network(net with {Ticket="wrong"},req,req.HttpContext.Response),409);
Expect(Network(net with {Ticket=ticket},req,req.HttpContext.Response),204);
Expect(Network(net with {Ticket=ticket},req,req.HttpContext.Response),409);
Expect(Admin("a","approve","activate-"+digest),409);
Expect(Report(report with {Sequence=0},req),204);
Expect(Admin("a","approve","activate-"+digest),409);
Expect(Report(report,req),204);
Expect(Admin("a","approve","activate-"+digest),200);
Expect(Admin("a","approve","activate-"+digest),409);
Expect(Admin("b","approve","activate-"+digest),200);
if(!File.Exists("queue/activate-"+digest)) throw new Exception("Activation missing");
StateFile("idle");
var ctx=new DefaultHttpContext();
ctx.Request.Host=new HostString("portal.corp.test");
ctx.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("sub","employee")},"test"));
var split=JsonSerializer.Serialize(new SplitDns("corp.test","10.0.0.11","10.0.0.11"));
Expect(Submit(new("policy",split.Replace("corp.test","evil.test")),ctx.User,logs,ctx.Response),400);
Expect(Submit(new("policy",split),ctx.User,logs,ctx.Response),200);
Expect(Network(net,req,req.HttpContext.Response),204);
req.Headers["X-TrustForge-Policy"]="1";
Expect(Network(net with {OS="linux"},req,req.HttpContext.Response),204);
Expect(Network(net,req,req.HttpContext.Response),200);
Expect(Network(net with {Revision=1},req,req.HttpContext.Response),204);
Expect(Admin("a","withdraw",""),200);
Expect(Network(net with {Revision=1},req,req.HttpContext.Response),200);
var multi=new SplitDns("corp.test","192.168.77.11","192.168.77.11",Mode:"auto",
    SangforInterface:"auto",SangforCIDR:"auto",HuaweiInterface:"SecoClient",HuaweiCIDR:"10.12.0.0/16");
IResult Publish(SplitDns p)=>Submit(new("policy",JsonSerializer.Serialize(p)),ctx.User,logs,ctx.Response);
Expect(Publish(multi with {Mode="unknown"}),400);
Expect(Publish(multi with {HuaweiCIDR="auto"}),400);
Expect(Publish(multi with {SangforCIDR="10.1.2.3/16"}),400);
Expect(Publish(multi with {SangforInterface=""}),400);
foreach(var mode in new[]{"native","managed","auto"})Expect(Publish(multi with { Mode=mode }),200);
var legacy=(IValueHttpResult)Network(net,req,req.HttpContext.Response);
if(!JsonSerializer.Serialize(legacy.Value).Contains("upgradeRequired"))throw new Exception("legacy policy");
req.Headers["X-TrustForge-Policy"]="2";
foreach(var os in new[]{"windows","linux"}){
    var result=Network(net with { OS=os },req,req.HttpContext.Response);
    Expect(result,200);
    if(!JsonSerializer.Serialize(((IValueHttpResult)result).Value).Contains("SecoClient"))throw new Exception("missing profile");
}
CaLifecycle.MovePolicy("192.168.77.11","192.168.77.21");
var changed=JsonSerializer.Serialize(((IValueHttpResult)Status()).Value);
if(!changed.Contains("192.168.77.21") || changed.Contains("192.168.77.11"))throw new Exception("policy address migration");
Expect(Admin("a","withdraw",""),200);
File.WriteAllText("EndpointSetup.exe","MZfixture");
File.WriteAllText("signing.pem","test public key");
var pin=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes("signing.pem")));
File.WriteAllText("status.json",JsonSerializer.Serialize(new {phase="idle",counter=1,pin,updated=now}));
var installer=(Microsoft.AspNetCore.Http.HttpResults.FileContentHttpResult)Installer(ctx);
var content=installer.FileContents.ToArray();
var len=BitConverter.ToInt32(content,content.Length-4);
var meta=JsonSerializer.Deserialize<JsonElement>(content.AsSpan(content.Length-4-len,len));
var join=new Join("employee-pc",digest,meta.GetProperty("invite").GetString()!);
Expect(Apply(join),204);
if(ApprovedSubjects().Contains("employee"))throw new Exception("Pending application is not a binding");
Expect(Apply(join),401);
var waiting=JsonSerializer.SerializeToElement(((IValueHttpResult)Status()).Value).GetProperty("waiting")[0];
Expect(Admin("a","accept",waiting.GetProperty("id").GetString()!),200);
if(!ApprovedSubjects().Contains("employee"))throw new Exception("Approved subject missing");
Expect(Admin("a","accept",waiting.GetProperty("id").GetString()!),409);
string PairTicket(){
    var result=Installer(ctx,true);
    var code=JsonSerializer.SerializeToElement(((IValueHttpResult)result).Value).GetProperty("code").GetString();
    return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes("pair:"+code)));
}
var shared=new Join("pc-02",new string('c',64),PairTicket());
var next=PairTicket();
Expect(Apply(shared),401);
shared=shared with {Invite=next};
Expect(Apply(shared),204);
Expect(Apply(shared),401);
ctx.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("sub","other")},"test"));
Expect(Apply(shared with {Invite=PairTicket()}),409);
var pending=JsonSerializer.SerializeToElement(((IValueHttpResult)Status()).Value).GetProperty("waiting")[0];
Expect(Admin("a","accept",pending.GetProperty("id").GetString()!),200);
if(!JsonSerializer.Serialize(((IValueHttpResult)Status()).Value).Contains("\"User\":\"employee\""))throw new Exception("Missing owner");
Console.WriteLine("PASS: pairing replacement, replay, conflicting owner and approval");
Console.WriteLine("PASS: personal installer, replay prevention, approvals, policy distribution and withdrawal");
Console.WriteLine("PASS: distinct approvals, device authentication and coverage gates");
Directory.SetCurrentDirectory(Path.GetTempPath());
Directory.Delete(folder,true);
