using System.Security.Claims;
using System.Text.Json;
using TrustForge.Api;
using static TrustForge.Api.CaLifecycle;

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
Console.WriteLine("PASS: distinct approvals, device authentication and coverage gates");
Directory.SetCurrentDirectory(Path.GetTempPath());
Directory.Delete(folder,true);
