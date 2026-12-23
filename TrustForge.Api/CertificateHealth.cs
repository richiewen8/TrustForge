using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Extensions.Options;
using TrustForge.Core.CertificateJobs;
using TrustForge.Persistence;

namespace TrustForge.Api;

internal sealed record LiveCertificate(string Domain, int Port, string? Fingerprint, DateTimeOffset? Expires,
    double? Days, string[] Issues, bool NeedsCertificate);
internal sealed record RepairRequest(Guid? LastJob, string? Fingerprint, bool Policy, bool Issue);

internal sealed class CertificateHealth(ConsoleStore store, EnrollmentChecks checks, IConfiguration config,
    IOptions<CertificateRenewalOptions> renewal, IOptions<TechnitiumDnsOptions> dns)
{
    private static readonly SemaphoreSlim Slots = new(12);
    private bool Worker => config.GetValue<bool>("CertificateJobs:Worker:Enabled");
    private static readonly TimeSpan Lead = TimeSpan.FromDays(30);

    // Only the registered target and a fixed protocol list are used. Never follow redirects.
    internal async Task<IResult> Check(Guid id, CancellationToken ct)
    {
        var result = await Assess(id, ct);
        return result.Report == null ? Results.NotFound() : Results.Ok(result.Report);
    }

    internal async Task<IResult> Repair(Guid id, RepairRequest request, ClaimsPrincipal user,
        CertificateJobCoordinator coordinator, CancellationToken ct)
    {
        var subject = user.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(subject)) return Results.Forbid();
        var current = await Assess(id, ct);
        if (current.Plan != request || (!request.Policy && !request.Issue))
            return Results.Conflict(new { error = "检测结果已改变，请重新检查" });
        if (request.Policy && !await store.RepairPolicyAsync(id, ct))
            return Results.Conflict(new { error = "服务已停用或策略已变更" });
        if (!request.Issue) return Results.Ok(new { policy = true });
        try
        {
            var job = await coordinator.CreateManualJobAsync(id, subject,
                $"health-{request.LastJob:N}-{request.Fingerprint}", ct);
            return Results.Ok(new { jobId = job.Id });
        }
        catch (CertificateJobActiveConflictException)
        { return Results.Conflict(new { error = "service_job_active" }); }
    }

    private async Task<(object? Report, RepairRequest? Plan)> Assess(Guid id, CancellationToken ct)
    {
        var data = await store.HealthAsync(id, ct);
        if (data == null) return (null, null);
        var s = data.Service;
        var issues = new List<string>();
        var live = new List<LiveCertificate>();
        var now = DateTimeOffset.UtcNow;
        var due = data.Expires - s.RenewalLeadTime;
        bool policy = s.Enabled && (!s.RenewalEnabled || s.RenewalLeadTime != Lead);
        bool running = data.Latest is { FinishedAt: null };
        bool failed = data.Latest?.State is "Failed" or "FailedRolledBack" or "RollbackFailed";
        if (!Worker) issues.Add("任务处理器未启用");
        if (!s.Enabled) issues.Add("服务已停用");
        if (!s.RenewalEnabled) issues.Add("自动续期关闭");
        if (s.RenewalLeadTime != Lead) issues.Add("提前量不是 30 天");
        if (data.Fingerprint == null) issues.Add("无活动证书");
        else if (data.Expires <= now) issues.Add("活动证书过期");
        else if (due <= now) issues.Add("已进入续期窗口");
        if (data.Revoked) issues.Add("存在吊销记录，请人工核对");
        if (failed) issues.Add("最近任务失败");
        if (data.LastAlert?.DeliveryState == "Failed" || data.FailureAlert?.DeliveryState == "Failed")
            issues.Add("告警投递失败");
        if (data.LastFailure != null && data.FailureAlert == null) issues.Add("未找到失败告警");
        if (s.Enabled)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                using var root = X509Certificate2.CreateFromPem(checks.RootPem());
                var ip = await Target(s.Host, timeout.Token);
                if (ip == null) issues.Add("需要唯一的内网 IPv4 部署地址");
                else
                {
                    bool mail = s.ReloadActionId.StartsWith("stalwart-", StringComparison.OrdinalIgnoreCase)
                        || s.HealthCheckId.StartsWith("stalwart-", StringComparison.OrdinalIgnoreCase)
                        || s.CertificatePath.Contains("/stalwart", StringComparison.OrdinalIgnoreCase);
                    int[] ports = mail && !IPAddress.IsLoopback(ip) ? [443, 465, 993, 25] : [443];
                    foreach (var domain in s.Sans.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        if (Uri.CheckHostName(domain) != UriHostNameType.Dns ||
                            !dns.Value.AllowedZones.Any(z => domain.Equals(z, StringComparison.OrdinalIgnoreCase) ||
                                domain.EndsWith("." + z, StringComparison.OrdinalIgnoreCase)))
                        {
                            issues.Add($"{domain} 需使用授权区域内的具体域名");
                            continue;
                        }
                        try
                        {
                            var addresses = await Dns.GetHostAddressesAsync(domain, AddressFamily.InterNetwork, timeout.Token);
                            if (addresses.Length == 0 || addresses.Any(a => !a.Equals(ip) &&
                                !(IPAddress.IsLoopback(ip) && ServerEnrollment.LocalAddresses().Contains(a.ToString()))))
                                issues.Add($"{domain} 解析与部署地址不符");
                        }
                        catch (SocketException) { issues.Add($"{domain} 无法解析"); }
                        live.AddRange(await Task.WhenAll(ports.Select(p => Probe(ip, domain, p, root, data.Fingerprint, timeout.Token))));
                    }
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { issues.Add("检查超时"); }
            catch (SocketException) { issues.Add("部署主机无法解析"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
            { issues.Add("主机根 CA 读取失败"); }
        }
        var next = failed && data.Latest?.Id == data.LastFailure?.Id && s.RenewalEnabled && s.Enabled &&
            Worker && !data.Revoked && due <= now ? data.LastFailure?.FinishedAt + renewal.Value.MinimumRenewalInterval : null;
        bool issue = Worker && s.Enabled && !running && !data.Revoked &&
            live.Any(l => l.Fingerprint != null) &&
            (data.Fingerprint == null || data.Expires <= now.Add(Lead) || live.Any(l => l.NeedsCertificate));
        var plan = new RepairRequest(data.Latest?.Id, data.Fingerprint, policy && !running && !data.Revoked, issue);
        return (new {
            s.Id, s.Enabled, s.RenewalEnabled, leadDays = s.RenewalLeadTime.TotalDays, data.Fingerprint, data.Expires,
            due, data.Latest, data.LastFailure, data.Retry, data.FailureAlert, data.LastAlert, running, issues, live,
            checkedAt = DateTimeOffset.UtcNow, next, scanMinutes = renewal.Value.ScanInterval.TotalMinutes,
            retryMinutes = renewal.Value.MinimumRenewalInterval.TotalMinutes,
            repair = plan
        }, plan);
    }

    private static async Task<IPAddress?> Target(string host, CancellationToken ct)
    {
        if (host is "127.0.0.1" or "localhost") return IPAddress.Loopback;
        if (IPAddress.TryParse(host, out var address)) return ServerEnrollment.PrivateIp(host) ? address : null;
        if (Uri.CheckHostName(host) != UriHostNameType.Dns) return null;
        var ips = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, ct);
        return ips.Length == 1 && ServerEnrollment.PrivateIp(ips[0].ToString()) ? ips[0] : null;
    }

    internal static async Task<LiveCertificate> Probe(IPAddress ip, string domain, int port, X509Certificate2 root,
        string? expected, CancellationToken ct)
    {
        var issues = new List<string>();
        string? fingerprint = null;
        DateTimeOffset? expires = null;
        double? days = null;
        bool replace = false;
        await Slots.WaitAsync(ct);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            var token = limit.Token;
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(ip, port, token);
            var stream = tcp.GetStream();
            if (port == 25) await StartTls(stream, token);
            using var tls = new SslStream(stream, false, (_, cert, _, errors) =>
            {
                if (cert is not X509Certificate2 leaf) return false;
                fingerprint = leaf.GetCertHashString(HashAlgorithmName.SHA256);
                expires = leaf.NotAfter.ToUniversalTime();
                var lifetime = expires.Value - leaf.NotBefore.ToUniversalTime();
                days = Math.Round(lifetime.TotalDays, 3);
                if (Math.Abs((lifetime - Lead * 3).TotalMinutes) > 2) issues.Add("非 90 天");
                if (expires <= DateTimeOffset.UtcNow) issues.Add("已过期");
                else if (expires <= DateTimeOffset.UtcNow.Add(Lead)) issues.Add("剩余不足 30 天");
                if (!string.Equals(expected, fingerprint, StringComparison.OrdinalIgnoreCase)) issues.Add("指纹不符");
                if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch)) issues.Add("域名不匹配");
                if (errors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors)) issues.Add("证书链或日期无效");
                replace = issues.Count > 0;
                return errors == SslPolicyErrors.None;
            });
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions {
                TargetHost = domain,
                CertificateChainPolicy = new X509ChainPolicy {
                    TrustMode = X509ChainTrustMode.CustomRootTrust, CustomTrustStore = { root },
                    DisableCertificateDownloads = true, RevocationMode = X509RevocationMode.NoCheck,
                    ApplicationPolicy = { new Oid("1.3.6.1.5.5.7.3.1") }
                }
            }, token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { issues.Add("连接超时"); }
        catch (Exception e) when (e is IOException or SocketException or AuthenticationException)
        { if (issues.Count == 0) issues.Add("连接或 TLS 握手失败"); }
        finally { Slots.Release(); }
        return new(domain, port, fingerprint, expires, days, issues.ToArray(), replace);
    }

    private static async Task StartTls(NetworkStream stream, CancellationToken ct)
    {
        async Task Reply(string code)
        {
            var buffer = new byte[1];
            var line = new StringBuilder();
            for (int i = 0; i < 8192; i++)
            {
                await stream.ReadExactlyAsync(buffer, ct);
                if (buffer[0] != 10) { line.Append((char)buffer[0]); continue; }
                if (line.Length < 4 || !line.ToString().StartsWith(code, StringComparison.Ordinal)) throw new IOException();
                if (line[3] == ' ') return;
                line.Clear();
            }
            throw new IOException();
        }
        await Reply("220");
        await stream.WriteAsync("EHLO trustforge.internal\r\n"u8.ToArray(), ct);
        await Reply("250");
        await stream.WriteAsync("STARTTLS\r\n"u8.ToArray(), ct);
        await Reply("220");
    }
}
