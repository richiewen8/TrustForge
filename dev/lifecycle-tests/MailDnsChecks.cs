using Microsoft.Extensions.Options;
using TrustForge.Api;
using TrustForge.Core;

sealed class MailDnsChecks:HttpMessageHandler,IHttpClientFactory
{
    readonly HashSet<(string exchange,ushort preference)> entries=[];
    public HttpClient CreateClient(string name)=>new(this,false);
    public async Task Verify()
    {
        const string zone="corp.test";
        Environment.SetEnvironmentVariable("TF_MX_FIXTURE","fixture");
        var dns=new TechnitiumDnsChallengeProvider(this,new EnvironmentSecretResolver(),Options.Create(
            new TechnitiumDnsOptions{BaseUrl="http://127.0.0.1",ApiTokenSecretRef="secret://env/TF_MX_FIXTURE",AllowedZones=[zone]}));
        async Task Check(ConsoleRecord record,int status=204)
        {
            if(await dns.ConsoleRecordsAsync(zone,record,default) is not IStatusCodeHttpResult response || response.StatusCode!=status)
                throw new Exception("Unexpected DNS status");
        }
        var first=new ConsoleRecord(zone,zone,"MX","Mail.corp.test.",300,"add",null,10);
        await Check(first with {Preference=null},400);
        await Check(first with {Value="192.168.1.1"},400);
        await Check(first with {Value="10 mail.corp.test"},400);
        await Check(first);
        await Check(first with {Value="backup.corp.test",Preference=20});
        await Check(first with {Action="update",Previous=first.Value,PreviousPreference=10,Value="new.corp.test",Preference=0});
        if(await dns.ConsoleRecordsAsync(zone,null,default) is not IValueHttpResult {Value:List<ZoneEntry> rows} ||
            rows.Count!=2 || !rows.Any(r=>r.Preference==0 && r.Value=="new.corp.test"))throw new Exception("MX readback");
        await Check(first with {Action="delete",Value="new.corp.test",Preference=0});
        if(!entries.SetEquals([("backup.corp.test",20)]))throw new Exception("MX sibling changed");
        Console.WriteLine("PASS MX list, add, edit, delete and validation");
    }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        var f=Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct));
        var action=request.RequestUri!.Segments.Last();
        if(action!="get"){
            if(f["type"]!="MX" || f["domain"]!="corp.test" || f["overwrite"]!="false")throw new Exception("Bad MX request");
            var old=(f["exchange"].ToString(),ushort.Parse(f["preference"].ToString()));
            if(action=="add")entries.Add(old);
            else if(!entries.Remove(old))throw new Exception("Wrong MX key");
            if(action=="update")entries.Add((f["newExchange"].ToString(),ushort.Parse(f["newPreference"].ToString())));
        }
        var records=entries.Select(e=>new{name="corp.test",type="MX",ttl=300,rData=new{e.exchange,e.preference}});
        return new(){Content=JsonContent.Create(new {status="ok",response=new {records}})};
    }
}
