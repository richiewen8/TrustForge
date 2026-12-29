using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TrustForge.Api;

internal sealed record ConsoleRecord(string Zone, string Name, string Type, string Value, int Ttl, string Action, string? Previous,
    ushort? Preference = null, ushort? PreviousPreference = null);
internal sealed record ZoneEntry(string Name, string Type, string? Value, uint Ttl, bool Locked, bool Disabled=false, ushort? Preference=null);

public sealed partial class TechnitiumDnsChallengeProvider
{
    internal async Task<IResult> ConsoleRecordsAsync(string zone, ConsoleRecord? change, CancellationToken ct, bool primaryMove=false)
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
            var items = new List<ZoneEntry>();
            foreach (var r in doc.RootElement.GetProperty("response").GetProperty("records").EnumerateArray())
            {
                var type = r.GetProperty("type").GetString();
                string? key = type switch { "A" or "AAAA" => "ipAddress", "TXT" => "text", "CNAME" => "cname", "MX" => "exchange", _ => null };
                if (key is null || !r.GetProperty("rData").TryGetProperty(key, out var value)) continue;
                var name = r.GetProperty("name").GetString() ?? "";
                items.Add(new ZoneEntry(name, type!, value.GetString(), r.GetProperty("ttl").GetUInt32(),
                    Protected(name, zone) || (type=="MX" && value.GetString()==".") || r.TryGetProperty("disabled", out var disabled) && disabled.GetBoolean(),
                    r.TryGetProperty("disabled", out var off) && off.GetBoolean(),
                    type=="MX" ? r.GetProperty("rData").GetProperty("preference").GetUInt16() : null));
            }
            return Results.Ok(items);
        }
        if (string.IsNullOrWhiteSpace(change.Name) || string.IsNullOrWhiteSpace(change.Value)
            || change.Action is not ("add" or "update" or "delete") || change.Type is not ("A" or "AAAA" or "CNAME" or "TXT" or "MX"))
            return Results.BadRequest();
        string owner = change.Name.TrimEnd('.').ToLowerInvariant();
        if (owner.Length > 253 || !Regex.IsMatch(owner, @"^[a-z0-9_-]{1,63}(\.[a-z0-9_-]{1,63})*$")
            || !(owner.Equals(zone, StringComparison.OrdinalIgnoreCase) || owner.EndsWith("." + zone, StringComparison.OrdinalIgnoreCase))
            || (Protected(owner, zone) && !primaryMove)) return Results.BadRequest(new { error = "域名无效、区域不匹配或记录受保护" });
        if (change.Action != "delete" && change.Ttl < 1) return Results.BadRequest();
        form.Remove("listZone");
        form["domain"] = owner;
        form["type"] = change.Type;
        form["ttl"] = change.Ttl.ToString(System.Globalization.CultureInfo.InvariantCulture);
        form["overwrite"] = "false";
        var old = change.Action == "update" ? change.Previous : change.Value;
        if (string.IsNullOrEmpty(old)) return Results.BadRequest();
        if (change.Type == "MX")
        {
            static string Normalize(string name) {
                var value=name.Trim().ToLowerInvariant();
                return value.EndsWith('.') ? value[..^1] : value;
            }
            static bool ValidExchange(string name) => name.Length<=253 && name.Contains('.') &&
                !System.Net.IPAddress.TryParse(name,out _) &&
                name.Split('.').All(label=>label.Length is >0 and <=63 && label[0]!='-' && label[^1]!='-' &&
                    label.All(c=>char.IsAsciiLetterOrDigit(c) || c=='-'));
            var exchange=Normalize(change.Value);
            var previous=Normalize(old);
            var preference=change.Action=="update" ? change.PreviousPreference : change.Preference;
            if (preference is null || change.Preference is null || !ValidExchange(exchange) || !ValidExchange(previous))
                return Results.BadRequest(new {error="MX 需要完整邮件服务器域名和 0–65535 的优先级 / Enter a mail server hostname and preference (0–65535)"});
            form["exchange"]=previous;
            form["preference"]=preference.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if(change.Action=="update")
            {
                form["newExchange"]=exchange;
                form["newPreference"]=change.Preference.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        else if (change.Type == "TXT")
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

    internal async Task<string?> EnrollmentAddressAsync(string zone, string name, string? create, CancellationToken ct)
    {
        if (await ConsoleRecordsAsync(zone, null, ct) is not IValueHttpResult { Value: List<ZoneEntry> entries })
            return null;
        var records = entries.Where(r => r.Name.TrimEnd('.').Equals(name, StringComparison.OrdinalIgnoreCase)
            && r.Type is "A" or "CNAME").ToArray();
        if (records.Length == 1 && records[0].Type == "A" && !records[0].Locked)
            return records[0].Value;
        if (records.Length == 0 && create is not null &&
            await ConsoleRecordsAsync(zone, new(zone, name, "A", create, 300, "add", null), ct)
                is IStatusCodeHttpResult { StatusCode: 204 })
            return create;
        return null;
    }

    private bool Protected(string owner, string zone) =>
        owner.StartsWith("_acme-challenge.", StringComparison.OrdinalIgnoreCase) ||
        (zone.Equals(_options.AllowedZones.FirstOrDefault(), StringComparison.OrdinalIgnoreCase) &&
         new[] { "api.", "ca.", "id.", "portal.", "dns." }.Any(prefix => owner.Equals(prefix + zone, StringComparison.OrdinalIgnoreCase)));
}
