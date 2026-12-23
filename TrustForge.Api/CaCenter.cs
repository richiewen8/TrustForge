using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace TrustForge.Api;

internal static class CaCenter
{
    const string Site = "/var/www/trustforge-ca/";
    sealed record Policy(string Directory, string? Duration, bool Crl);

    internal static async Task<IResult> Status(IConfiguration config, CancellationToken ct)
    {
        if (!File.Exists(Site + "policy.json"))
            return Results.Ok(new { configured = false });
        try
        {
            var policy = JsonSerializer.Deserialize<Policy>(await File.ReadAllTextAsync(Site + "policy.json", ct),
                JsonSerializerOptions.Web);
            if (policy == null || policy.Directory != config["SmallstepAcme:DirectoryUrl"] ||
                !Uri.TryCreate(policy.Directory, UriKind.Absolute, out var directory) || directory.Scheme != "https")
                return Results.Problem("门户与 ACME 配置不一致，请重新生成门户。");

            using var root = X509CertificateLoader.LoadCertificateFromFile(config["SmallstepAcme:RootCertificatePath"]
                ?? "/etc/trustforge/secrets/root_ca.crt");
            using var issuer = X509CertificateLoader.LoadCertificateFromFile(Site + "intermediate.crt");
            var origin = new UriBuilder(directory) { Port = -1, Path = "/" }.Uri;
            var crl = new Uri(directory, "/1.0/crl");
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
                { Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 1048576 };
            async Task<bool> Probe(Uri uri, Func<byte[], bool> test)
            {
                try { return test(await http.GetByteArrayAsync(uri, ct)); }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or CryptographicException)
                { return false; }
            }
            static bool Has(byte[] bytes, string key, string? expected = null)
            {
                using var json = JsonDocument.Parse(bytes);
                return json.RootElement.ValueKind == JsonValueKind.Object &&
                    json.RootElement.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String &&
                    (expected == null || value.GetString() == expected);
            }
            static object Info(X509Certificate2 cert) => new
            {
                cert.Subject, cert.Issuer, from = cert.NotBefore.ToUniversalTime(), until = cert.NotAfter.ToUniversalTime(),
                fingerprint = cert.GetCertHashString(HashAlgorithmName.SHA256)
            };
            var checks = await Task.WhenAll(
                Probe(new Uri(directory, "/health"), b => Has(b, "status", "ok")),
                Probe(directory, b => Has(b, "newOrder")),
                Probe(new Uri(origin, "root.cer"), b => b.AsSpan().SequenceEqual(root.RawData)),
                Probe(new Uri(origin, "root.crt"), b =>
                {
                    using var pem = X509CertificateLoader.LoadCertificate(b);
                    return pem.RawData.AsSpan().SequenceEqual(root.RawData);
                }),
                policy.Crl ? Probe(crl, b => b.Length > 2 && b[0] == 0x30) : Task.FromResult(false));
            return Results.Ok(new
            {
                configured = true, origin, directory, crl, policy.Duration, crlEnabled = policy.Crl,
                healthy = checks[0], acme = checks[1], portal = checks[2] && checks[3], crlAvailable = checks[4],
                root = Info(root), intermediate = Info(issuer)
            });
        }
        catch (Exception e) when (e is IOException or JsonException or CryptographicException or UnauthorizedAccessException)
        {
            return Results.Problem("无法读取 CA 公开证书或门户配置，请检查部署。");
        }
    }
}
