using System.Net;
using System.Net.NetworkInformation;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Renci.SshNet;
using TrustForge.Core.CertificateJobs;
using TrustForge.Core.ManagedServices;
using TrustForge.Persistence;

namespace TrustForge.Api;

internal sealed class EnrollmentRequest
{
    public required string Host { get; init; }
    public required int Port { get; init; }
    public required string Fingerprint { get; init; }
    public required string Username { get; init; }
    public required string Password { get; init; }
    public string? SudoPassword { get; init; }
    public required string Domain { get; init; }
    public required string Dns { get; init; }
    public string? Name { get; init; }
    public string? OfflineWeb { get; init; }
    public bool DnsOnly { get; init; }
    public bool TrustCa { get; init; }
    public string? CaFingerprint { get; init; }
    public Guid? PeerId { get; init; }
    public string Path { get; init; } = "/";
    public string PeerPath { get; init; } = "/health/ready";
}

internal sealed class ServerEnrollment(ConsoleStore inventory, IManagedServiceStore services,
    TechnitiumDnsChallengeProvider dns, IOptions<TechnitiumDnsOptions> options,
    EnrollmentChecks checks, IConfiguration settings, ILinuxCertificateDeployer deployer,
    CertificateJobCoordinator jobs, TimeProvider clock, ILogger<ServerEnrollment> log)
{
    private static readonly SemaphoreSlim Gate = new(1);
    private const string KeyDir = "/var/lib/trustforge/enrollment";
    internal static bool PrivateIp(string? value) =>
        IPAddress.TryParse(value, out var ip) && ip.ToString() == value &&
        ip.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];

    internal static string[] LocalAddresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Select(a => a.Address.ToString()).Where(PrivateIp).Distinct().ToArray();

    internal static string Resource(string name)
    {
        using var stream = typeof(ServerEnrollment).Assembly.GetManifestResourceStream("Enrollment." + name)
            ?? throw new InvalidOperationException("Missing enrollment resource");
        using var reader = new StreamReader(stream);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(reader.ReadToEnd().Replace("\r\n", "\n")));
    }

    private static string PublicKey(string file)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        Directory.CreateDirectory(KeyDir, mode | UnixFileMode.UserExecute);
        using RSA rsa = RSA.Create(3072);
        if (File.Exists(file))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(file));
            rsa.ImportFromPem(json.RootElement.GetProperty("privateKeyPem").GetString());
        }
        else
        {
            string tmp = file + "." + Guid.NewGuid().ToString("N");
            try
            {
                using (var stream = new FileStream(tmp, new FileStreamOptions
                       { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = mode }))
                    JsonSerializer.Serialize(stream, new { username = "trustforge-deployer", privateKeyPem = rsa.ExportRSAPrivateKeyPem() });
                File.Move(tmp, file);
            }
            finally { File.Delete(tmp); }
        }
        using MemoryStream pem = new(Encoding.ASCII.GetBytes(rsa.ExportRSAPrivateKeyPem()));
        using var key = new PrivateKeyFile(pem);
        return "ssh-rsa " + Convert.ToBase64String(key.HostKeyAlgorithms.First().Data) + " trustforge";
    }

    private sealed class EnrollmentFailure(string message) : Exception(message);

    private static async Task<string> RemoteAsync(SshClient client, string password, object payload, CancellationToken ct)
    {
        // sudo may consume one line, or none with NOPASSWD. Never put secrets in argv or logs.
        const string loader = "import sys,json,base64; f=sys.stdin.buffer; line=f.readline(); " +
            "line=line if line.startswith(b\"TFDATA:\") else f.readline(); " +
            "payload=json.loads(line[7:]); exec(compile(base64.b64decode(payload[\"program\"]),\"enroll-server.py\",\"exec\"))";
        using var cmd = client.CreateCommand("sudo -kS -p '' -- /usr/bin/python3 -I -c '" + loader + "'");
        cmd.CommandTimeout = TimeSpan.FromSeconds(50);
        var execution = cmd.ExecuteAsync(ct);
        using (Stream input = cmd.CreateInputStream())
        {
            var bytes = Encoding.UTF8.GetBytes(password + "\nTFDATA:" + JsonSerializer.Serialize(payload) + "\n");
            try { await input.WriteAsync(bytes, ct); await input.FlushAsync(ct); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        await execution;
        if (cmd.ExitStatus != 0)
        {
            var detail = cmd.Error.Split('\n').FirstOrDefault(l => l.StartsWith("TFERROR:", StringComparison.Ordinal));
            throw new EnrollmentFailure(detail is null ? "远端执行失败，请检查 sudo 密码、权限和 Python 3" : detail[8..]);
        }
        return cmd.Result.Trim();
    }

    public async Task<IResult> RunAsync(EnrollmentRequest req, ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.FindFirstValue("sub") is not string actor) return Results.Forbid();
        var domain = req.Domain?.Trim().TrimEnd('.').ToLowerInvariant() ?? "";
        var zone = options.Value.AllowedZones.Where(z => !string.IsNullOrWhiteSpace(z)
            && domain.EndsWith("." + z, StringComparison.OrdinalIgnoreCase)).MaxBy(z => z.Length);
        var offline=req.OfflineWeb!=null;
        if(offline && (req.DnsOnly || req.OfflineWeb is not ("nginx" or "apache2") ||
            req.Password!="" || req.Username!="" || !string.IsNullOrEmpty(req.SudoPassword)))
            return Results.BadRequest(new {error="离线接入仅适用于 Nginx 或 Apache，无需提供登录凭据"});
        var local = LocalAddresses();
        var password = string.IsNullOrEmpty(req.SudoPassword) ? req.Password : req.SudoPassword;
        if (!OperatingSystem.IsLinux() || !PrivateIp(req.Host) || local.Contains(req.Host) || !local.Contains(req.Dns)
            || req.Port is < 1 or > 65535 || !offline && !Regex.IsMatch(req.Username ?? "", @"\A[a-z_][a-z0-9_-]{0,31}\z")
            || !Regex.IsMatch(req.Fingerprint ?? "", @"\ASHA256:[A-Za-z0-9+/]{43}\z")
            || !offline && (string.IsNullOrEmpty(req.Password) || req.Password.Length > 512 || string.IsNullOrEmpty(password)
            || password.Length > 512 || password.IndexOfAny(['\r','\n','\0']) >= 0 || password.StartsWith("TFDATA:", StringComparison.Ordinal)))
            return Results.BadRequest(new { error = "检查内网目标 IP、主机 DNS、SSH 用户、密码和 SHA256 指纹" });
        if (zone is null || domain.Length > 253 || domain.Split('.').Any(label =>
            !Regex.IsMatch(label, @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z")))
            return Results.BadRequest(new { error = "请填写后台授权区域内的完整域名" });
        if (!req.DnsOnly && (string.IsNullOrWhiteSpace(req.Name) || req.Name.Length > 128 ||
            !settings.GetValue<bool>("CertificateJobs:Worker:Enabled") || settings.GetValue<bool>("CertificateJobs:Simulation:Enabled")))
            return Results.BadRequest(new { error = "请填写服务名并启用正式证书任务处理器" });
        if (!await Gate.WaitAsync(0, ct)) return Results.Conflict(new { error = "已有接入操作，请稍后重试" });
        var stage = "SSH 身份验证";
        try
        {
            stage = "校验根 CA 指纹";
            string? rootCa = !req.DnsOnly || req.TrustCa ? checks.RootPem() : null;
            string? caFingerprint = rootCa == null ? null : EnrollmentChecks.Fingerprint(rootCa);
            if (rootCa != null && (!req.TrustCa || caFingerprint != req.CaFingerprint))
                throw new EnrollmentFailure("请重新核对 SHA-256 指纹并确认安装主机根证书");
            if (!req.DnsOnly && !offline && (!EnrollmentChecks.ValidPath(req.Path) || !EnrollmentChecks.ValidPath(req.PeerPath)
                || !await checks.ValidPeerAsync(req.PeerId, req.Host, ct)))
                throw new EnrollmentFailure("请选择另一台已登记的单域名内网服务器和有效的健康检查路径");
            stage = "SSH 身份验证";
            log.LogInformation("Enrollment {Actor} {Host} {Domain} DNS only: {DnsOnly}", actor, req.Host, domain, req.DnsOnly);
            string program = Resource("enroll-server.py");
            string web;
            using var client = offline ? null : new SshClient(req.Host, req.Port, req.Username!, req.Password);
            if(client is null)web=req.OfflineWeb!;
            else {
            client.ConnectionInfo.Timeout = TimeSpan.FromSeconds(10);
            foreach (var algorithm in client.ConnectionInfo.HostKeyAlgorithms.Keys.Where(k => k != "ssh-ed25519").ToArray())
                client.ConnectionInfo.HostKeyAlgorithms.Remove(algorithm);
            client.HostKeyReceived += (_, e) => e.CanTrust = "SHA256:" + e.FingerPrintSHA256 == req.Fingerprint;
            await client.ConnectAsync(ct);
            if (req.DnsOnly)
            {
                stage = "读取内网 A 记录";
                var expected = await dns.EnrollmentAddressAsync(zone, domain, null, ct);
                if (!PrivateIp(expected)) throw new EnrollmentFailure("主机 DNS 缺少唯一有效的内网 A 记录，请先在 DNS 管理中添加 " + domain);
                stage = "配置内网解析";
                await RemoteAsync(client, password, new { mode = "dns", program, rootCa, caFingerprint, dns=req.Dns, zone, zones=options.Value.AllowedZones, domain, expected }, ct);
                return Results.Ok(new { domain, expected });
            }
            stage = "识别 Web 服务";
            web = await RemoteAsync(client, password, new { mode = "probe", program, domain }, ct);
            if (web is not ("apache2" or "nginx")) throw new EnrollmentFailure("无法识别 Web 服务");
            }
            stage = "核对服务登记";
            var matches = await inventory.FindDomainAsync(domain, ct);
            if (matches.Length > 1) throw new EnrollmentFailure("存在多个同域名服务，请先核对登记");
            var old = matches.SingleOrDefault();
            var id = old?.Id ?? Guid.NewGuid();
            string dir = $"/etc/trustforge/tls/{id:N}/current";
            string keyFile = $"{KeyDir}/{id:N}.json";
            string credential = "secret://file/" + keyFile;
            var create = new CreateManagedServiceRequest(req.Name, "production", user.FindFirstValue("preferred_username") ?? actor,
                req.Host, req.Port, req.Fingerprint, credential, Guid.Parse("11111111-1111-1111-1111-111111111111"),
                [domain], dir+"/certificate.pem", dir+"/chain.pem", dir+"/private-key.pem", "root","root","0600",
                "trustforge-certctl-v1", $"{web}-{id:N}", $"tls-{id:N}", true, "30.00:00:00");
            if (!create.TryCreate(clock.GetUtcNow(), out var created, out var errors)) return Results.ValidationProblem(errors);
            var service = created! with { Id = id };
            if (old is not null && (!old.Enabled || old.Host != req.Host || old.Port != req.Port || old.HostKeyFingerprint != req.Fingerprint
                || old.SshCredentialRef != credential || old.ReloadActionId != service.ReloadActionId || old.Sans.Count != 1))
                throw new EnrollmentFailure("已存在手动登记或不同配置的服务。仅修复域名解析请使用“配置内网 DNS”");
            stage = "创建或校验 A 记录";
            if (await dns.EnrollmentAddressAsync(zone, domain, req.Host, ct) != req.Host)
                throw new EnrollmentFailure("存在冲突记录或受保护域名，请检查 DNS 管理");
            stage = "保存部署身份";
            var publicKey = PublicKey(keyFile);
            if (old is null && !await services.TryAddAsync(service, ct)) throw new EnrollmentFailure("登记冲突，请刷新");
            stage = "安装助手并同步配置";
            var config = new { service.CertificatePath,service.ChainPath,service.PrivateKeyPath,service.FileOwner,service.FileGroup,
                service.FileMode,service.RemoteHelperId,service.ReloadActionId,service.HealthCheckId };
            var payload=new {
                mode="install", program, rootCa, caFingerprint, dns=req.Dns, zone, zones=options.Value.AllowedZones, domain, expected=req.Host,
                web, publicKey, id=id.ToString("N"), config=JsonSerializer.SerializeToElement(config, JsonSerializerOptions.Web),
                installer=Resource("install-target-helper.sh"),helper=Resource("trustforge-certctl")
            };
            if (offline)
            {
                var encoded=Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new {payload, fingerprint=req.Fingerprint}));
                var script="#!/usr/bin/python3 -I\nimport base64,json\nsetup=json.loads(base64.b64decode('"+encoded+"'))\npayload=setup['payload']\npayload['offlineFingerprint']=setup['fingerprint']\n"
                    +Encoding.UTF8.GetString(Convert.FromBase64String(program));
                return Results.Ok(new {serviceId=id,script,sha256=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(script)))});
            }
            await RemoteAsync(client!, password, payload, ct);
            stage = "验证部署身份";
            await deployer.ConnectAndValidateAsync(service, ct);
            stage = "提交签发任务";
            var job = await jobs.CreateManualJobAsync(id, actor, "enroll-" + id.ToString("N"), ct);
            stage = "排队双向 HTTPS 验证";
            EnrollmentChecks.Store(new(new(id, req.PeerId, req.Path, req.PeerPath, req.Dns), job.Id, "等待签发", "等待签发", null));
            return Results.Ok(new { serviceId=id, jobId=job.Id, web, state=job.State.ToString() });
        }
        catch (EnrollmentFailure e) { return Results.BadRequest(new { error = stage + "：" + e.Message }); }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Enrollment failed {Stage} {Host} {ErrorType}", stage, req.Host, e.GetType().Name);
            return Results.Problem(stage + "失败，请核对主机指纹、权限、目标服务和网络。可按原参数重试。", statusCode:502);
        }
        finally { Gate.Release(); }
    }
}
