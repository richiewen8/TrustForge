using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;
using DnsServerCore.Dns;
using DnsServerCore.Dns.Zones;
using TechnitiumLibrary.Net;
using TechnitiumLibrary.Net.Dns;
using TechnitiumLibrary.Net.Dns.ResourceRecords;

namespace TrustForge.Api;

internal sealed record MailCheck(string Name, string Status, string Detail, DateTimeOffset? Expires = null);
internal sealed record MailScan(string Domain, DateTimeOffset At, MailCheck[] Checks);
internal sealed record MailPair(string Domain, string Address, string Secret, bool Enabled);
internal static class MailPolicy
{
    internal static Dictionary<string,string> Tags(string value)
    {
        var tags=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var part in value.Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
        {
            var kv=part.Split('=',2,StringSplitOptions.TrimEntries);
            if(kv.Length!=2 || kv[0].Length==0 || !tags.TryAdd(kv[0],kv[1]))throw new FormatException();
        }
        return tags;
    }

    internal static string Key(string value)
    {
        var tags=Tags(value);
        if(tags.GetValueOrDefault("v","DKIM1")!="DKIM1" || !tags.TryGetValue("p",out var p))throw new FormatException();
        byte[] bytes=Convert.FromBase64String(p);
        if(tags.GetValueOrDefault("k","rsa")=="ed25519" && bytes.Length==32 && bytes.Any(b=>b!=0))return "Ed25519";
        if(tags.GetValueOrDefault("k","rsa")!="rsa")throw new FormatException();
        using var key=RSA.Create();
        key.ImportSubjectPublicKeyInfo(bytes,out var used);
        if(used!=bytes.Length || key.KeySize<2048)throw new FormatException();
        return "RSA "+key.KeySize;
    }

    internal static IEnumerable<MailCheck> Inspect(string zone,IEnumerable<ZoneEntry> entries)
    {
        var records=entries.Where(e=>!e.Disabled).ToArray();
        var host="mail."+zone;
        string[] Values(string name,string type)=>records.Where(r=>r.Type==type &&
            r.Name.TrimEnd('.').Equals(name,StringComparison.OrdinalIgnoreCase)).Select(r=>r.Value??"").ToArray();
        var mx=Values(zone,"MX");
        var ips=Values(host,"A");
        yield return new("MX",mx.Any(m=>m.TrimEnd('.').Equals(host,StringComparison.OrdinalIgnoreCase))?"ok":"error",string.Join(", ",mx));
        yield return new("A",ips.Length>0?"ok":"error",string.Join(", ",ips));
        var spf=Values(zone,"TXT").Where(v=>Regex.IsMatch(v,@"^v=spf1(\s|$)",RegexOptions.IgnoreCase)).ToArray();
        var status="error";
        if(spf.Length==1)
        {
            var terms=spf[0].ToLowerInvariant().Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            int end=Array.FindIndex(terms,t=>t is "all" or "+all" or "-all" or "~all" or "?all");
            if(end<0)status="warning";
            else if(terms[end] is "-all" or "~all")
            {
                var allow=terms.Take(end).Select(t=>t.TrimStart('+')).ToArray();
                status=end==terms.Length-1 && ips.Length!=0 && ips.All(ip=>allow.Contains("ip4:"+ip)||allow.Contains("ip4:"+ip+"/32")||
                    allow.Contains("a:"+host)||(allow.Contains("mx")&&mx.Any(m=>m.TrimEnd('.')==host)))?"ok":"warning";
            }
        }
        yield return new("SPF",status,string.Join(" | ",spf));
        var dmarc=Values("_dmarc."+zone,"TXT").Where(v=>v.StartsWith("v=DMARC1",StringComparison.OrdinalIgnoreCase)).ToArray();
        status="error";
        if(dmarc.Length==1)
        {
            try
            {
                var tags=Tags(dmarc[0]);
                if(tags.GetValueOrDefault("v")=="DMARC1" && tags.GetValueOrDefault("p") is "none" or "quarantine" or "reject"
                    && (!tags.TryGetValue("pct",out var pct)||int.TryParse(pct,out int n)&&n is >=0 and <=100)
                    && tags.GetValueOrDefault("adkim","r") is "r" or "s" && tags.GetValueOrDefault("aspf","r") is "r" or "s") status="ok";
            }
            catch(FormatException){}
        }
        yield return new("DMARC",status,string.Join(" | ",dmarc));
        var suffix="._domainkey."+zone;
        var found=new HashSet<string>();
        foreach(var group in records.Where(e=>e.Type=="TXT"&&e.Name.TrimEnd('.').EndsWith(suffix,StringComparison.OrdinalIgnoreCase))
                    .GroupBy(e=>e.Name.TrimEnd('.').ToLowerInvariant()).OrderBy(g=>g.Key))
        {
            string? alg=null;
            if(group.Count()==1)
            {
                try { alg=Key(group.First().Value??""); }
                catch(Exception e) when(e is FormatException or CryptographicException or ArgumentException){}
            }
            if(alg!=null)found.Add(alg.Split(' ')[0]);
            yield return new("DKIM "+group.Key[..^suffix.Length],alg!=null?"ok":"error",alg??"invalid");
        }
        foreach(var alg in new[]{"RSA","Ed25519"})
            if(!found.Contains(alg))yield return new("DKIM "+alg,"error","missing");
    }
}

internal static class DkimUpdates
{
    // Local root provisions the shared secret. No web request carries TSIG material.
    const string FileName="/etc/trustforge/mail-dkim.json";
    internal static MailCheck Check(DnsServer? dns,string domain,string[] addresses)
    {
        const string title="DKIM · TSIG";
        if(!File.Exists(FileName))return new(title,"manual","manual");
        if(dns==null)return new(title,"error","dns");
        var pair=JsonSerializer.Deserialize<MailPair>(File.ReadAllBytes(FileName))!;
        if(pair.Domain!=domain || Convert.FromBase64String(pair.Secret).Length!=32 ||
            !IPAddress.TryParse(pair.Address,out var ip) || ip.AddressFamily!=AddressFamily.InterNetwork)
            return new(title,"error","conflict");
        var zone=dns.AuthZoneManager.GetAuthZoneInfo(domain);
        if(zone is null || zone.Disabled || zone.Type!=AuthZoneType.Primary)return new(title,"error","dns");
        string name="tf-dkim."+domain, owner="*._domainkey."+domain;
        var keys=dns.TsigKeys?.ToDictionary(x=>x.Key,x=>x.Value)??new Dictionary<string,TsigKey>();
        var acl=NetworkAccessControl.Parse(pair.Address+"/32");
        bool hasKey=keys.TryGetValue(name,out var current);
        if(hasKey && (current!.SharedSecret!=pair.Secret || current.Algorithm!=TsigAlgorithm.HMAC_SHA256))
            return new(title,"error","conflict");
        var policies=zone.UpdateSecurityPolicies;
        bool matching=policies?.Count==1 && policies.TryGetValue(name,out var map) && map.Count==1 &&
            map.TryGetValue(owner,out var types) && types.SequenceEqual([DnsResourceRecordType.TXT]) &&
            zone.UpdateNetworkACL?.Count==1 && zone.UpdateNetworkACL.First().ToString()==acl.ToString();
        bool clean=zone.Update==AuthZoneUpdate.Deny && !(policies?.Count>0) && !(zone.UpdateNetworkACL?.Count>0);
        if(!clean && !(matching&&zone.Update==AuthZoneUpdate.UseSpecifiedNetworkACL))
            return new(title,"error","conflict");
        if(!pair.Enabled)
        {
            if(matching){
                zone.Update=AuthZoneUpdate.Deny;
                zone.UpdateSecurityPolicies=null;
                zone.UpdateNetworkACL=null;
                dns.AuthZoneManager.SaveZoneFile(domain);
            }
            if(keys.Remove(name)){dns.TsigKeys=keys;dns.SaveConfigFile();}
            return new(title,"manual","manual");
        }
        if(!addresses.Contains(pair.Address))return new(title,"error","address");
        if(!hasKey)
        {
            keys.Add(name,new TsigKey(name,pair.Secret,TsigAlgorithm.HMAC_SHA256));
            dns.TsigKeys=keys;
            dns.SaveConfigFile();
        }
        if(clean)
        {
            zone.UpdateSecurityPolicies=new Dictionary<string,IReadOnlyDictionary<string,IReadOnlyList<DnsResourceRecordType>>>{
                [name]=new Dictionary<string,IReadOnlyList<DnsResourceRecordType>>{[owner]=new[]{DnsResourceRecordType.TXT}}};
            zone.UpdateNetworkACL=new[]{acl};
            zone.Update=AuthZoneUpdate.UseSpecifiedNetworkACL;
            dns.AuthZoneManager.SaveZoneFile(domain);
        }
        return new(title,"ok",pair.Address+" · "+owner+" TXT");
    }
}

internal sealed class MailSecurity(IServiceScopeFactory scopes,DnsServerHostedService engine,IHttpClientFactory clients,
    ILogger<MailSecurity> log):BackgroundService
{
    private readonly SemaphoreSlim gate=new(1);
    private volatile MailScan? last;
    private DateTimeOffset next;
    private string incident="";
    internal IResult View(HttpResponse response)
    {
        response.Headers.CacheControl="no-store";
        return Results.Ok(new{report=last});
    }

    private static async Task<MailCheck> Probe(string host,int port,CancellationToken ct)
    {
        string name=port switch {443=>"HTTPS",465=>"SMTPS",_=>"IMAPS"}+" · "+port;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var tcp=new TcpClient();
            await tcp.ConnectAsync(host,port,timeout.Token);
            using var tls=new SslStream(tcp.GetStream());
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost=host},timeout.Token);
            var cert=(X509Certificate2)tls.RemoteCertificate!;
            var until=new DateTimeOffset(cert.NotAfter.ToUniversalTime());
            if(port!=443)
            {
                var bytes=new byte[4];
                await tls.ReadExactlyAsync(bytes.AsMemory(),timeout.Token);
                var prefix=System.Text.Encoding.ASCII.GetString(bytes);
                if(!new string(prefix).StartsWith(port==465?"220 ":"* OK",StringComparison.OrdinalIgnoreCase)
                    && !(port==465&&new string(prefix)=="220-"))return new(name,"error","banner",until);
            }
            return new(name,until<DateTimeOffset.UtcNow.AddDays(14)?"warning":"ok",tls.SslProtocol.ToString(),until);
        }
        catch(Exception e)when(!ct.IsCancellationRequested)
        {
            return new(name,"error",e is System.Security.Authentication.AuthenticationException?"tls":"offline");
        }
    }
    private async Task<MailCheck> Sso(string host,CancellationToken ct)
    {
        try{
            using var res=await clients.CreateClient("ZoneSetup").GetAsync("https://"+host+"/api/sso",ct);
            res.EnsureSuccessStatusCode();
            using var doc=JsonDocument.Parse(await res.Content.ReadAsByteArrayAsync(ct));
            var id=doc.RootElement.GetProperty("client_id").GetString();
            return new("Mailnora SSO",id=="tf-mailnora"?"ok":"warning",id=="tf-mailnora"?id:"client");
        }catch(Exception)when(!ct.IsCancellationRequested){return new("Mailnora SSO","error","offline");}
    }

    internal async Task Scan(CancellationToken ct)
    {
        if(!await gate.WaitAsync(0,ct))return;
        try
        {
            var checks=new List<MailCheck>();
            string domain="";
            try
            {
                var config=MailConfig.Load();
                if(config==null){last=null;return;}
                domain=config.Domain;
                using var scope=scopes.CreateScope();
                var dns=scope.ServiceProvider.GetRequiredService<TechnitiumDnsChallengeProvider>();
                try
                {
                    var result=await dns.ConsoleRecordsAsync(domain,null,ct);
                    if((result as IValueHttpResult)?.Value is not List<ZoneEntry> entries)throw new InvalidDataException();
                    checks.AddRange(MailPolicy.Inspect(domain,entries));
                    checks.Add(DkimUpdates.Check(engine.Engine,domain,entries.Where(e=>!e.Disabled&&e.Type=="A"&&
                        e.Name.TrimEnd('.')=="mail."+domain).Select(e=>e.Value??"").ToArray()));
                }
                catch(Exception)when(!ct.IsCancellationRequested){checks.Add(new("DNS","error","dns"));}
                var host="mail."+domain;
                checks.AddRange(await Task.WhenAll(Probe(host,443,ct),Probe(host,465,ct),Probe(host,993,ct),Sso(host,ct)));
            }
            catch(Exception)when(!ct.IsCancellationRequested){checks.Add(new("Mailnora","error","config"));}
            var now=DateTimeOffset.UtcNow;
            last=new(domain,now,checks.ToArray());
            var bad=checks.Where(c=>c.Status is "error" or "warning").ToList();
            string reason=string.Join(", ",bad.Take(20).Select(x=>x.Name+" "+x.Status));
            if(reason!=incident||now>=next&&bad.Count>0)
            {
                incident=reason;
                next=now.AddHours(6);
                log.LogWarning("Mail security {Domain}: {Result}",domain,reason.Length==0?"recovered":reason);
                try{await AdminMail.SecurityAlert(domain,reason,bad.Any(x=>x.Status=="error"),ct);}
                catch(Exception)when(!ct.IsCancellationRequested){next=now.AddMinutes(15);log.LogWarning("Mail security notification failed");}
            }
        }
        finally{gate.Release();}
    }
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(15),ct);
        while(!ct.IsCancellationRequested){
            await Scan(ct);
            await Task.Delay(TimeSpan.FromMinutes(5),ct);
        }
    }
}
