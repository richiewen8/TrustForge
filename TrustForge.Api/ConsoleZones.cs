using System.Text.Json;
using System.Text.RegularExpressions;

namespace TrustForge.Api;

internal sealed record NewZone(string Zone);

public sealed partial class TechnitiumDnsChallengeProvider
{
    private const string ZoneFile = "/var/lib/trustforge/enrollment/dns-zones.json";
    private static readonly SemaphoreSlim ZoneLock = new(1);
    private static bool ValidZone(string value) => value.Length is > 2 and <= 253 &&
        Regex.IsMatch(value, @"\A(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z](?:[a-z0-9-]{0,61}[a-z0-9])?\z") &&
        !value.EndsWith(".arpa", StringComparison.Ordinal) && !value.EndsWith(".localhost", StringComparison.Ordinal);

    internal static void LoadConsoleZones(TechnitiumDnsOptions options)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(ZoneFile)) return;
        var extra = JsonSerializer.Deserialize<string[]>(File.ReadAllText(ZoneFile)) ?? [];
        options.AllowedZones = options.AllowedZones.Concat(extra.Where(ValidZone))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal async Task<IResult> CreateZoneAsync(NewZone body, IConfiguration config, CancellationToken ct)
    {
        var name = body.Zone?.Trim().TrimEnd('.').ToLowerInvariant() ?? "";
        if (!ValidZone(name)) return Results.BadRequest(new { error = "请填写完整的内网域名，如 corp.internal" });
        if (!OperatingSystem.IsLinux() || !config.GetValue<bool>("DnsServer:Enabled") ||
            !Uri.TryCreate(_options.BaseUrl, UriKind.Absolute, out var uri) || uri.Host != "127.0.0.1" ||
            uri.AbsolutePath != "/" || uri.UserInfo.Length != 0 || uri.Scheme != "http" || uri.Port != 5380)
            return Results.BadRequest(new { error = "仅支持本机 Technitium 5380 管理入口" });

        await ZoneLock.WaitAsync(ct);
        using var client = httpClientFactory.CreateClient("ZoneSetup");
        string? token = null;
        try
        {
            if (_options.AllowedZones.Any(z => z.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("." + z, StringComparison.OrdinalIgnoreCase) || z.EndsWith("." + name, StringComparison.OrdinalIgnoreCase)))
                return Results.Conflict(new { error = "区域已存在或与现有区域重叠。子域名请在已有区域添加记录" });
            var (local, scoped) = await GetConfigurationAsync(ct);
            var pass = (await File.ReadAllTextAsync("/etc/trustforge/secrets/dns-admin-password", ct)).TrimEnd('\r','\n');
            using var login = await client.PostAsync(new Uri(local, "/api/user/login"),
                new FormUrlEncodedContent(new Dictionary<string,string> { ["user"]="admin", ["pass"]=pass }), ct);
            using var auth = await EnsureApiSuccessAsync(login, ct);
            token = auth.RootElement.GetProperty("token").GetString() ?? throw new InvalidOperationException();
            async Task<JsonElement> Call(string path, Dictionary<string,string> fields)
            {
                using var request = CreateApiRequest(local, token, path, fields);
                using var response = await client.SendAsync(request, ct);
                using var doc = await EnsureApiSuccessAsync(response, ct);
                return doc.RootElement.Clone();
            }
            var list = await Call("/api/zones/list", new());
            bool existing = list.GetProperty("response").GetProperty("zones").EnumerateArray()
                .Any(z => name.Equals(z.GetProperty("name").GetString(), StringComparison.OrdinalIgnoreCase));
            if (!existing)
            {
                await Call("/api/zones/create", new() { ["zone"]=name, ["type"]="Primary" });
                await Call("/api/zones/permissions/set", new() { ["zone"]=name,
                    ["userPermissions"]="trustforge-acme|true|true|true" });
            }
            // Never change existing ACLs. Verify with the restricted account before allowing DNS-01.
            await SendApiAsync(local, scoped, "/api/zones/records/get",
                new() { ["zone"]=name, ["domain"]=name, ["listZone"]="true" }, ct);
            var folder = Path.GetDirectoryName(ZoneFile)!;
            Directory.CreateDirectory(folder);
            string[] prior = File.Exists(ZoneFile) ? JsonSerializer.Deserialize<string[]>(File.ReadAllText(ZoneFile)) ?? [] : [];
            string temp = Path.Combine(folder, Path.GetRandomFileName());
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(prior.Append(name).Distinct()));
                File.Move(temp, ZoneFile, true);
            }
            finally { File.Delete(temp); }
            _options.AllowedZones = [.._options.AllowedZones, name];
            return Results.Ok(new { zone=name, existing });
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or
            InvalidOperationException or JsonException or KeyNotFoundException or TaskCanceledException)
        {
            return Results.BadRequest(new { error = "区域未接入，请检查本机 DNS 管理凭据、区域是否已创建、trustforge-acme 区域权限和配置目录。不会覆盖已有区域权限" });
        }
        finally
        {
            ZoneLock.Release();
            if (token != null)
            {
                using var logout = CreateApiRequest(uri, token, "/api/user/logout", new());
                try { using var response = await client.SendAsync(logout, CancellationToken.None); }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
            }
        }
    }
}
