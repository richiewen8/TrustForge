using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TrustForge.Api;

internal sealed record ConsoleRecord(string Zone, string Name, string Type, string Value, int Ttl, string Action, string? Previous);

public sealed partial class TechnitiumDnsChallengeProvider
{
    internal async Task<IResult> ConsoleRecordsAsync(string zone, ConsoleRecord? change, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(zone) || !_options.AllowedZones.Contains(zone, StringComparer.OrdinalIgnoreCase))
            return Results.Forbid();
        var (uri, token) = await GetConfigurationAsync(ct);
        Dictionary<string, string> form = new() { ["zone"] = zone, ["domain"] = zone, ["listZone"] = "true" };
        if (change is null)
        {
            using var request = CreateApiRequest(uri, token, "/api/zones/records/get", form);
            using var response = await httpClientFactory.CreateClient("TechnitiumDns").SendAsync(request, ct);
            using var doc = await EnsureApiSuccessAsync(response, ct);
            var items = new List<object>();
            foreach (var r in doc.RootElement.GetProperty("response").GetProperty("records").EnumerateArray())
            {
                var type = r.GetProperty("type").GetString();
                string? key = type switch { "A" or "AAAA" => "ipAddress", "TXT" => "text", "CNAME" => "cname", _ => null };
                if (key is null || !r.GetProperty("rData").TryGetProperty(key, out var value)) continue;
                var name = r.GetProperty("name").GetString() ?? "";
                items.Add(new { name, type, value = value.GetString(), ttl = r.GetProperty("ttl").GetUInt32(),
                    locked = Protected(name, zone) || r.TryGetProperty("disabled", out var disabled) && disabled.GetBoolean() });
            }
            return Results.Ok(items);
        }
        if (string.IsNullOrWhiteSpace(change.Name) || string.IsNullOrWhiteSpace(change.Value)
            || change.Action is not ("add" or "update" or "delete") || change.Type is not ("A" or "AAAA" or "CNAME" or "TXT"))
            return Results.BadRequest();
        string owner = change.Name.TrimEnd('.').ToLowerInvariant();
        if (owner.Length > 253 || !Regex.IsMatch(owner, @"^[a-z0-9_-]{1,63}(\.[a-z0-9_-]{1,63})*$")
            || !(owner.Equals(zone, StringComparison.OrdinalIgnoreCase) || owner.EndsWith("." + zone, StringComparison.OrdinalIgnoreCase))
            || Protected(owner, zone)) return Results.BadRequest(new { error = "域名无效、区域不匹配或记录受保护" });
        if (change.Action != "delete" && change.Ttl < 1) return Results.BadRequest();
        form.Remove("listZone");
        form["domain"] = owner;
        form["type"] = change.Type;
        form["ttl"] = change.Ttl.ToString(System.Globalization.CultureInfo.InvariantCulture);
        form["overwrite"] = "false";
        var old = change.Action == "update" ? change.Previous : change.Value;
        if (string.IsNullOrEmpty(old)) return Results.BadRequest();
        if (change.Type == "TXT")
        {
            if (change.Action == "add") form["text"] = change.Value;
            else form["characterStringsBase64"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(old));
            if (change.Action == "update") form["newText"] = change.Value;
        }
        else if (change.Type == "CNAME")
            form["cname"] = change.Value;
        else
        {
            form["ipAddress"] = old;
            if (change.Action == "update") form["newIpAddress"] = change.Value;
        }
        using var write = CreateApiRequest(uri, token, "/api/zones/records/" + change.Action, form);
        using var result = await httpClientFactory.CreateClient("TechnitiumDns").SendAsync(write, ct);
        using var payload = await result.Content.ReadFromJsonAsync<JsonDocument>(ct);
        return result.IsSuccessStatusCode && payload?.RootElement.GetProperty("status").GetString() == "ok"
            ? Results.NoContent() : Results.BadRequest(new { error = "DNS 拒绝变更，请检查记录值、重复记录和区域授权" });
    }

    private static bool Protected(string owner, string zone) =>
        owner.StartsWith("_acme-challenge.", StringComparison.OrdinalIgnoreCase) ||
        new[] { "api.", "ca.", "id." }.Any(prefix => owner.Equals(prefix + zone, StringComparison.OrdinalIgnoreCase));
}
