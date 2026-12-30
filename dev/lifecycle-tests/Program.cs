using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TrustForge.Api;
using TrustForge.Core.CertificateJobs;
using TrustForge.Core.ManagedServices;
using TrustForge.Persistence;

if(args.Contains("--signature-fixture")){await new SignatureChecks().Worker();return;}
MailSecurityChecks.Verify();
if(args.Contains("--mail-security"))return;
PermissionChecks.Verify();
if(args.Contains("--permission-checks"))return;
var dbReport = new DatabaseReport(100000, new[]{"trustforge","stepca","keycloak"}
    .Select(name=>new DatabaseRow(name,true,2048,2,100,170012)).ToArray(),
    [new VerifiedBackup("verified",99000,512)],false,2000000000);
if(DatabaseMonitor.Problem(dbReport,100001)!="" ||
   DatabaseMonitor.Problem(dbReport,100301)=="" ||
   DatabaseMonitor.Problem(dbReport with{Failed=true},100001)=="" ||
   DatabaseMonitor.Problem(dbReport with{History=[]},100001)=="" ||
   DatabaseMonitor.Problem(dbReport with{Free=1000},100001)=="")
    throw new Exception("database monitoring thresholds");
Console.WriteLine("PASS database alert and backup thresholds");
if(EnrollmentChecks.ServicePath("MAIL.corp.test","/status.php")!="/api/sso" ||
   EnrollmentChecks.ServicePath("office.corp.test","/")!="/healthcheck" ||
   EnrollmentChecks.ServicePath("nextcloud.corp.test","/")!="/status.php")throw new Exception("service probe");
MailDelegationChecks.Verify();
await new SignatureChecks().Verify();
await new EnterpriseMailChecks().Verify();
await new IdentityChecks().Verify();
await new MailDnsChecks().Verify();
if(args.Contains("--identity-only"))return;

var cfg="Host=127.0.0.1;Port=55439;Database=tflifetest;Username=postgres;SSL Mode=Disable";

var builder=WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Services.AddTrustForgePersistence(cfg).AddScoped<LifecycleStore>();
await using var app=builder.Build();
await using var scope=app.Services.CreateAsyncScope();
var sp=scope.ServiceProvider;
var db=await sp.GetRequiredService<IDbContextFactory<TrustForgeDbContext>>().CreateDbContextAsync();
var services=sp.GetRequiredService<IManagedServiceStore>();
var store=sp.GetRequiredService<LifecycleStore>();
var legacy=sp.GetRequiredService<ConsoleStore>();
var fake=new FakeDns();
var config=Options.Create(new TechnitiumDnsOptions { BaseUrl="http://127.0.0.1",ApiTokenSecretRef="secret://env/TF_TEST",AllowedZones=["corp.test"] });
Environment.SetEnvironmentVariable("TF_TEST","fixture");
var dns=new TechnitiumDnsChallengeProvider(fake,new EnvironmentSecretResolver(),config);
var deploy=DispatchProxy.Create<ILinuxCertificateDeployer,Helper>();
var manager=new ServiceLifecycleManager(store,dns,config,deploy,sp.GetRequiredService<ILogger<ServiceLifecycleManager>>());
var ct=CancellationToken.None;
if((await db.Database.GetAppliedMigrationsAsync()).Any())throw new Exception("Expected empty disposable test database");
await db.Database.MigrateAsync("20261123125511_CertificateRevocations");
var id=Guid.NewGuid();
var now=DateTimeOffset.UtcNow;
var svc=new ManagedService(id,"Office","test","admin","10.0.0.12",22,"fingerprint","secret",Guid.NewGuid(),
    ["office.corp.test"],"cert","chain","key","owner","group","0600","helper","reload","check",true,TimeSpan.FromDays(30),true,now,now);
if(!await services.TryAddAsync(svc))throw new Exception();
await db.Database.MigrateAsync();
await sp.GetRequiredService<TrustForgeDatabaseMigrator>().ApplyAsync();
await legacy.InventoryAsync(ct);
await manager.Scan(ct);
async Task Run(string action,int code,string? next=null){
    var current=(await services.FindByIdAsync(id,ct))!;
    var result=await manager.Run(new(action,id,"Office",next,current.UpdatedAt,fake.Ip),"admin",ct);
    if(((IStatusCodeHttpResult)result).StatusCode!=code)throw new Exception(action+" "+System.Text.Json.JsonSerializer.Serialize(((IValueHttpResult)result).Value));
}
await Run("repair",200);
if(fake.Ip!=svc.Host)throw new Exception("repair");
await Run("detach",200);
if(fake.Ip!=null || (await services.FindByIdAsync(id,ct))!.Enabled || await legacy.ConfigureAsync(id,true,true,TimeSpan.FromDays(1),ct))throw new Exception("archive");
await Run("restore",200);
if(!(await services.FindByIdAsync(id,ct))!.RenewalEnabled || fake.Ip!=svc.Host)throw new Exception("restore");
await Run("move",409,"127.0.0.1");
fake.FailReadback=true;
await Run("move",409,"192.168.77.12");
if(fake.Ip!=svc.Host)throw new Exception("compensation");
await Run("move",200,"192.168.77.12");
if(fake.Ip!="192.168.77.12" || (await services.FindByIdAsync(id,ct))!.Host!=fake.Ip)throw new Exception("move");
fake.Ip="192.168.77.14";
await Run("realign",200);
if(fake.Ip!="192.168.77.12")throw new Exception("realign");
await Run("detach",200);
if((await legacy.FindDomainAsync("office.corp.test",ct)).Single().Id!=id)throw new Exception("archive must reserve domain");
await Run("retire",200);
await Run("restore",409);
if((await legacy.FindDomainAsync("office.corp.test",ct)).Length!=0)throw new Exception("retired domain");
var replacement=svc with {Id=Guid.NewGuid(),Name="Office replacement"};
if(!await services.TryAddAsync(replacement) || (await legacy.FindDomainAsync("office.corp.test",ct)).Single().Id!=replacement.Id)
    throw new Exception("replacement lookup");
var snapshots=await store.Scan(ct);
if(ServiceLifecycleManager.Inspect(snapshots.Single(x=>x.Service.Id==replacement.Id),snapshots,[])!="missing")
    throw new Exception("retired service should not block replacement");
if((await store.Events(ct)).Length!=7)throw new Exception("history");
var addr=ServerEnrollment.LocalAddresses().First();
fake.Core=new[]{"api","portal","ca","id","dns"}.ToDictionary(x=>x+".corp.test",_=>"10.0.0.11");
var command=new LifecycleCommand("primary",null,"10.0.0.11",addr);
fake.FailCore="ca.corp.test";
if(await manager.Run(command,"test",ct,true) is not IStatusCodeHttpResult {StatusCode:409} ||
   fake.Core.Values.Any(ip=>ip!="10.0.0.11"))throw new Exception("primary compensation");
fake.FailCore=null;
if(await manager.Run(command,"test",ct,true) is not IStatusCodeHttpResult {StatusCode:200} ||
   fake.Core.Values.Any(ip=>ip!=addr))throw new Exception("primary migration");
Console.WriteLine("PASS primary migration and compensation");
Console.WriteLine("PASS migration, repair, archive guard, restore, rollback, move, retirement, audit");

public class Helper:DispatchProxy
{
    protected override object Invoke(MethodInfo? m,object?[]? args)=>m?.Name=="ConnectAndValidateAsync"?Task.CompletedTask:throw new Exception();
}
sealed class FakeDns:HttpMessageHandler,IHttpClientFactory
{
    public string? Ip,FailCore;
    public Dictionary<string,string> Core=new();
    public bool FailReadback;
    bool fail;
    public HttpClient CreateClient(string name)=>new(this,false);
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var form=Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct));
        switch(request.RequestUri!.Segments.Last()){
            case "update":
                string name=form["domain"].ToString();
                if(Core.ContainsKey(name)){
                    if(name==FailCore || Core[name]!=form["ipAddress"].ToString())throw new IOException();
                    Core[name]=form["newIpAddress"].ToString();
                    break;
                }
                if(Ip!=form["ipAddress"].ToString())throw new Exception();
                Ip=form["newIpAddress"].ToString();
                fail=FailReadback;FailReadback=false;break;
            case "add":Ip=form["ipAddress"].ToString();break;
            case "delete":Ip=null;break;
            case "get":if(fail){fail=false;throw new IOException();}break;
        }
        object[] records=Ip==null?[]:[new {name="office.corp.test",type="A",ttl=600,rData=new {ipAddress=Ip}}];
        records=[..records,..Core.Select(k=>new {name=k.Key,type="A",ttl=3600,rData=new {ipAddress=k.Value}})];
        return new HttpResponseMessage { Content=JsonContent.Create(new {status="ok",response=new {records}}) };
    }
}
