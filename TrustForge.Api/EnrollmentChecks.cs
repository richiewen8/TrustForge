using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using TrustForge.Core.CertificateJobs;
using TrustForge.Core.ManagedServices;
using TrustForge.Core.Security;

namespace TrustForge.Api;

internal sealed record CheckPair(Guid ServiceId, Guid? PeerId, string Path, string PeerPath, string? Dns = null);
internal sealed record CheckReport(CheckPair Pair, Guid? JobId, string Forward, string Reverse, DateTimeOffset? CheckedAt);

internal sealed class EnrollmentChecks(IManagedServiceStore services, ISecretResolver secrets,
    IOptions<SmallstepAcmeOptions> ca, IOptions<TechnitiumDnsOptions> zones, IConfiguration config)
{
    private const string Folder = "/var/lib/trustforge/enrollment/checks";

    internal string RootPem() => File.ReadAllText(ca.Value.RootCertificatePath ?? "/etc/trustforge/secrets/root_ca.crt");

    internal static string Fingerprint(string pem)
    {
        using var cert = X509Certificate2.CreateFromPem(pem);
        return cert.GetCertHashString(HashAlgorithmName.SHA256);
    }

    internal string? CurrentPin()
    {
        try { return Fingerprint(RootPem()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return null; }
    }

    internal static void Store(CheckReport report)
    {
        Directory.CreateDirectory(Folder);
        string file = $"{Folder}/{report.Pair.ServiceId:N}.json";
        string tmp = file + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(report));
            File.Move(tmp, file, true);
        }
        finally { File.Delete(tmp); }
    }

    internal static IEnumerable<CheckReport> Reports()
    {
        if (!Directory.Exists(Folder)) yield break;
        foreach (var file in Directory.EnumerateFiles(Folder, "*.json"))
        {
            CheckReport? report;
            try { report = JsonSerializer.Deserialize<CheckReport>(File.ReadAllText(file)); }
            catch (Exception e) when (e is IOException or JsonException) { continue; }
            if (report != null) yield return report;
        }
    }

    internal static bool ValidPath(string path) => path is "/" or "/healthcheck" or "/status.php" or "/health/ready" or "/api/sso";
    internal static string ServicePath(string domain,string selected) =>
        domain.Split('.')[0].ToLowerInvariant() switch {
            "mail" or "mailnora" => "/api/sso",
            "nextcloud" => "/status.php",
            "office" or "nextcloud-office" => "/healthcheck",
            _ => selected
        };

    private bool Eligible(ManagedService? service) =>
        service is { Enabled: true, Sans.Count: 1 } && ServerEnrollment.PrivateIp(service.Host)
        && service.Sans[0].Length <= 253 && Regex.IsMatch(service.Sans[0], @"\A[a-zA-Z0-9][a-zA-Z0-9.-]+\z")
        && zones.Value.AllowedZones.Any(z => service.Sans[0].EndsWith("." + z, StringComparison.OrdinalIgnoreCase));

    internal async Task<bool> ValidPeerAsync(Guid? peerId, string host, CancellationToken ct)
    {
        if (peerId == null) return true;
        var service = await services.FindByIdAsync(peerId.Value, ct);
        return Eligible(service) && service!.Host != host;
    }

    internal async Task<CheckReport> VerifyAsync(CheckPair pair, Guid? jobId, CancellationToken ct)
    {
        var source = await services.FindByIdAsync(pair.ServiceId, ct);
        var peer = pair.PeerId is Guid id ? await services.FindByIdAsync(id, ct) : null;
        if (!Eligible(source) || !ValidPath(pair.Path) || !ValidPath(pair.PeerPath) ||
            (pair.PeerId != null && (!Eligible(peer) || peer!.Host == source!.Host)))
            throw new InvalidOperationException("请选择不同的、已启用的单域名内网服务");
        string localHost = Uri.TryCreate(config["Console:SsoRedirectUri"], UriKind.Absolute, out var console)
            ? console.IdnHost : "api." + zones.Value.AllowedZones[0];
        if (peer == null && !Regex.IsMatch(localHost, @"\A[a-zA-Z0-9.-]+\z"))
            throw new InvalidOperationException("主机域名无效");
        string pin = Fingerprint(RootPem());
        var localIp = peer?.Host ?? ServerEnrollment.LocalAddresses().FirstOrDefault();
        if (peer == null && pair.Dns is not null && ServerEnrollment.LocalAddresses().Contains(pair.Dns))
            localIp = pair.Dns;
        if (localIp == null) throw new InvalidOperationException("未检测到主机 IP");
        pair=pair with {Path=ServicePath(source!.Sans[0],pair.Path),
            PeerPath=peer==null?"/health/ready":ServicePath(peer.Sans[0],pair.PeerPath)};
        var forward = ProbeAsync(source, peer?.Sans[0] ?? localHost, localIp, pair.PeerPath, pin, ct);
        var reverse = ProbeAsync(peer, source!.Sans[0], source.Host, pair.Path, pin, ct);
        await Task.WhenAll(forward, reverse);
        return new(pair, jobId, await forward, await reverse, DateTimeOffset.UtcNow);
    }

    private async Task<string> ProbeAsync(ManagedService? from, string domain, string ip, string path, string pin, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            string code = "import base64;exec(base64.b64decode(\"" + ServerEnrollment.Resource("https-check.py") + "\"))";
            string output;
            if (from is null)
            {
                using var process = Process.Start(new ProcessStartInfo("/usr/bin/python3")
                {
                    UseShellExecute = false, RedirectStandardOutput = true,
                    ArgumentList = { "-I", "-c", code, domain, ip, path, pin }
                })!;
                try { await process.WaitForExitAsync(timeout.Token); }
                catch { if (!process.HasExited) process.Kill(); throw; }
                output = await process.StandardOutput.ReadToEndAsync(timeout.Token);
            }
            else
            {
                using var client = await new SshLinuxCertificateDeployer(secrets).ConnectAsync(from, timeout.Token);
                // Only validated hostnames, canonical private IPs and allowlisted paths reach the command.
                using var command = client.CreateCommand($"/usr/bin/python3 -I -c '{code}' {domain} {ip} {path} {pin}");
                await command.ExecuteAsync(timeout.Token);
                output = command.ExitStatus == 0 ? command.Result : "远程检查执行失败";
            }
            return output.Trim() is { Length: > 0 and < 150 } result ? result : "无有效检查结果";
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return "连接失败或超时，请核对部署凭据和网络"; }
    }
}

// Probes run after the durable certificate job finishes. Peer downtime must never roll back a valid certificate.
internal sealed class EnrollmentMonitor(IServiceScopeFactory scopes, ILogger<EnrollmentMonitor> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                foreach (var pending in EnrollmentChecks.Reports().Where(r => r.CheckedAt is null && r.JobId.HasValue))
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var job = await scope.ServiceProvider.GetRequiredService<ICertificateJobStore>().FindByIdAsync(pending.JobId!.Value, ct);
                    if (job != null && job.FinishedAt == null) continue;
                    CheckReport report;
                    try
                    {
                        if (job?.State != CertificateJobState.Succeeded || job.ServiceId != pending.Pair.ServiceId)
                            throw new InvalidOperationException("签发未成功");
                        report = await scope.ServiceProvider.GetRequiredService<EnrollmentChecks>().VerifyAsync(pending.Pair, job.Id, ct);
                    }
                    catch (Exception) when (!ct.IsCancellationRequested)
                    {
                        const string message = "未完成，请核对签发任务、对端和内网解析后重测";
                        report = pending with { Forward = message, Reverse = message, CheckedAt = DateTimeOffset.UtcNow };
                    }
                    EnrollmentChecks.Store(report);
                }
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning("Enrollment checks: {Type}",e.GetType().Name); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
    }
}
