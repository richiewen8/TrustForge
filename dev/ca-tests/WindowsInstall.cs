using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using TrustForge.Api;
using static TrustForge.Api.CaLifecycle;

// Disposable Windows runners only. Serve the real installer and enrollment handlers on loopback.
internal static class WindowsInstall
{
    static void Check(bool ok, string name)
    {
        if(!ok) throw new InvalidOperationException(name);
    }

    internal static async Task Verify(string scenario, string packageDirectory)
    {
        Check(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true"
            && scenario is "clean" or "upgrade","requires a disposable Windows CI runner");
        var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"TrustForgeAgent");
        var bin=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"TrustForge Endpoint");
        Check(!Directory.Exists(dir) && !Directory.Exists(bin),"unexpected preexisting client");
        var tmp=Directory.CreateTempSubdirectory("tf-install-").FullName;
        Directory.SetCurrentDirectory(tmp);
        Directory.CreateDirectory("queue");
        File.Copy(Path.Combine(packageDirectory,"EndpointSetup.exe"),"EndpointSetup.exe");
        using var signing=RSA.Create(3072);
        File.WriteAllText("signing.pem",signing.ExportSubjectPublicKeyInfoPem());
        string Hash(byte[] v)=>Convert.ToHexStringLower(SHA256.HashData(v));
        var pin=Hash(File.ReadAllBytes("signing.pem"));
        File.WriteAllText("status.json",JsonSerializer.Serialize(new {phase="idle",pin,counter=1,updated=DateTimeOffset.UtcNow.ToUnixTimeSeconds()}));
        using var serverKey=RSA.Create(2048);
        var request=new CertificateRequest("CN=localhost",serverKey,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var names=new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection {new Oid("1.3.6.1.5.5.7.3.1")},false));
        // Schannel requires a Windows key container for the server credential.
        using var ephemeral=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddHours(1));
        using var cert=X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx),"",X509KeyStorageFlags.UserKeySet);
        using var trust=X509CertificateLoader.LoadCertificate(cert.RawData);
        using var store=new X509Store(StoreName.Root,StoreLocation.LocalMachine);
        store.Open(OpenFlags.ReadWrite);
        var builder=WebApplication.CreateBuilder();
        builder.Logging.AddFilter("Microsoft.AspNetCore.Server.Kestrel",LogLevel.Debug);
        builder.WebHost.ConfigureKestrel(k=>k.Listen(IPAddress.Loopback,0,o=>o.UseHttps(cert)));
        await using var app=builder.Build();
        var employee=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("sub","employee-ci")},"fixture"));
        app.MapPost("/workspace/installer",(HttpContext ctx)=>{
            ctx.User=employee;
            return Installer(ctx);
        });
        app.MapPost("/api/v1/endpoint/apply",CaLifecycle.Apply);
        app.MapPost("/api/v1/endpoint",CaLifecycle.Network);
        app.MapPost("/api/v1/ca-agent",CaLifecycle.Report);
        await app.StartAsync();
        store.Add(trust);
        try
        {
            var origin=app.Urls.Single().TrimEnd('/');
            using var client=new HttpClient {BaseAddress=new Uri(origin)};
            var ctx=new DefaultHttpContext();
            IResult Admin(string action,string value)=>Submit(new(action,value),employee,app.Services.GetRequiredService<ILoggerFactory>(),ctx.Response);
            JsonElement Value(IResult result)=>JsonSerializer.SerializeToElement(((IValueHttpResult)result).Value,JsonSerializerOptions.Web);
            string? previous=null;
            if(scenario=="upgrade")
            {
                await Run("msiexec.exe","/i",Path.Combine(packageDirectory,"previous.msi"),"/qn","/norestart");
                var token=Value(Admin("enroll","old-pc")).GetProperty("token").GetString();
                File.WriteAllText("config.json",JsonSerializer.Serialize(new {portal=origin,pin,token,minimum=1}));
                await Run("powershell.exe","-NoProfile","-NonInteractive","-Command",
                    "$ErrorActionPreference='Stop'; function Read-Host { (Get-FileHash .\\signing.pem).Hash }; "+
                    "& (Join-Path $env:ProgramFiles 'TrustForge Endpoint\\install-windows.ps1') -EnrollmentDirectory $PWD.Path; "+
                    "Start-Sleep -Seconds 5");
                previous=Hash(File.ReadAllBytes(Path.Combine(dir,"config.json")));
                File.WriteAllText(Path.Combine(dir,"state.json"),JsonSerializer.Serialize(new { Sequence=1, Fingerprint=pin }));
                File.WriteAllText(Path.Combine(dir,"network.json"),JsonSerializer.Serialize(new { @interface="not-connected", cidr="10.9.0.0/24",domain="0.0.1",primary="10.0.0.11",portalIP="10.0.0.11" }));
            }
            using var download=await client.PostAsync("/workspace/installer",null);
            var payload=await download.EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync();
            var exe=Path.Combine(tmp,"TrustForge-Setup.exe");
            File.WriteAllBytes(exe,payload);
            await Run(exe,"--quiet");
            var config=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(dir,"config.json")));
            var secret=config.GetProperty(scenario=="clean"?"Token":"token").GetString()!;
            Check(secret.Length==64 && !Encoding.ASCII.GetString(payload).Contains(secret),"secret in download");
            var fingerprint=Hash(Encoding.ASCII.GetBytes(secret));
            var id=Hash(Encoding.ASCII.GetBytes(fingerprint));
            if(previous!=null)
            {
                Check(previous==Hash(File.ReadAllBytes(Path.Combine(dir,"config.json"))),"config changed");
                Check(File.ReadAllText(Path.Combine(dir,"state.json")).Contains(pin),"lost CA state");
                Check(File.ReadAllText(Path.Combine(dir,"network.json")).Contains("not-connected"),"lost local policy");
            }
            else
            {
                var waiting=Value(Status()).GetProperty("waiting");
                Check(waiting.GetArrayLength()==1 && waiting[0].GetProperty("id").GetString()==id,"pending identity");
                Check(((IStatusCodeHttpResult)Admin("accept",id)).StatusCode==200,"approval");
            }
            var devices=Value(Status()).GetProperty("devices");
            Check(devices.GetArrayLength()==1 && devices[0].GetProperty("id").GetString()==id,"unexpected device identity");
            Check(Hash(File.ReadAllBytes(Path.Combine(dir,"signing.pem")))==pin,"signing key changed");
            foreach(var file in new[]{"trustforge-agent.exe","install-windows.ps1"})
                Check(Hash(File.ReadAllBytes(Path.Combine(bin,file)))==Hash(File.ReadAllBytes(Path.Combine(packageDirectory,file))),"wrong installed "+file);
            var n=BitConverter.ToInt32(payload,payload.Length-4);
            var code=JsonSerializer.Deserialize<JsonElement>(payload.AsSpan(payload.Length-4-n,n)).GetProperty("invite").GetString();
            using var replay=await client.PostAsJsonAsync("/api/v1/endpoint/apply",new {name="replay",key=fingerprint,invite=code});
            Check(replay.StatusCode==HttpStatusCode.Unauthorized,"invitation replay");
            await Run(Path.Combine(bin,"trustforge-agent.exe"));
            Check(Value(Status()).GetProperty("devices")[0].GetProperty("seen").GetInt64()>0,"no authenticated receipt");
            Console.WriteLine("PASS: single-file "+scenario+", HTTPS enrollment, identity, package bytes and replay");
        }
        finally { store.Remove(trust); await app.StopAsync(); }
    }

    static async Task Run(string exe,params string[] arguments)
    {
        var start=new ProcessStartInfo(exe) {UseShellExecute=false, CreateNoWindow=true};
        foreach(var arg in arguments)start.ArgumentList.Add(arg);
        using var process=Process.Start(start)!;
        await process.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromMinutes(2)).Token);
        Check(process.ExitCode==0,Path.GetFileName(exe)+" exit "+process.ExitCode);
    }
}
