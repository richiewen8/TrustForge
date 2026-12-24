using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using TrustForge.Core.Security;

namespace TrustForge.Api;

internal sealed record ConsoleLogin(string? Username, string? Password, string? RefreshToken, bool Logout = false,
    bool Sso = false, string? Code = null, string? Verifier = null, bool Restore = false, bool Portal = false);
internal sealed record ConsoleTokens(string Access, string Refresh, int Seconds, int RefreshSeconds);
internal sealed record NewUser(string Username, string Password, string Role, string Email);
internal sealed record UserChange(string? Role, bool? Grant, bool? Enabled);
internal sealed record NewTeam(string Name);
internal sealed record Membership(Guid GroupId, bool Grant);
internal sealed record AppGrant(string App, bool Grant);

internal sealed class ConsoleIdentity(IHttpClientFactory clients, IConfiguration config, ISecretResolver secrets, ILogger<ConsoleIdentity> log)
{
    private static readonly string[] Roles = ["PlatformAdmin", "CertificateOperator", "Auditor"];
    private static readonly Dictionary<string,string> Applications = new()
    {
        ["trustforge-web"] = "Auditor", ["nextcloud"] = "tf-access-nextcloud",
        ["stalwart"] = "tf-access-stalwart", ["technitium"] = "tf-access-technitium"
    };
    private readonly bool _managed = config.GetValue<bool>("Console:ManagedIdentity");
    private readonly HttpClient _http = clients.CreateClient("ConsoleIdentity");
    private readonly string _issuer = config["Authentication:Authority"]!.TrimEnd('/');

    private readonly string? _redirect = config["Console:SsoRedirectUri"];
    private bool SsoEnabled =>
        Uri.TryCreate(_redirect, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        uri.UserInfo == "" && uri.AbsoluteUri == uri.GetLeftPart(UriPartial.Authority) + "/" &&
        Uri.TryCreate(_issuer, UriKind.Absolute, out var issuer) && issuer.Scheme == "https";

    public IResult SsoSettings() => SsoEnabled
        ? Results.Ok(new { issuer = _issuer, redirect = _redirect, clientId = "trustforge-web" })
        : Results.NoContent();

    public async Task<IResult> LoginAsync(ConsoleLogin input, CancellationToken ct)
    {
        if (input.Sso && !SsoEnabled) return Results.BadRequest();
        var redirect = _redirect;
        if (input.Portal)
        {
            var zone = config["TechnitiumDns:AllowedZones:0"];
            if (!input.Sso || string.IsNullOrEmpty(zone) || Uri.CheckHostName(zone) != UriHostNameType.Dns)
                return Results.BadRequest();
            redirect = $"https://portal.{zone}/";
        }
        Dictionary<string,string> form = new() { ["client_id"] = input.Portal ? "tf-portal" : input.Sso ? "trustforge-web" : "trustforge-cli" };
        if (!string.IsNullOrEmpty(input.RefreshToken))
        {
            form["refresh_token"] = input.RefreshToken;
            if (!input.Logout) form["grant_type"] = "refresh_token";
        }
        else if (input.Sso && !input.Logout && input.Code is { Length: > 0 and <= 2048 }
            && input.Verifier is { Length: 43 })
        {
            form["grant_type"] = "authorization_code";
            form["code"] = input.Code;
            form["code_verifier"] = input.Verifier;
            form["redirect_uri"] = redirect!;
        }
        else if (!input.Sso && !input.Logout && !string.IsNullOrWhiteSpace(input.Username) && !string.IsNullOrEmpty(input.Password))
        {
            form["grant_type"] = "password";
            form["username"] = input.Username;
            form["password"] = input.Password;
        }
        else return Results.BadRequest();

        try
        {
            using var response = await _http.PostAsync(_issuer + "/protocol/openid-connect/" + (input.Logout ? "logout" : "token"),
                new FormUrlEncodedContent(form), ct);
            if (input.Logout) return Results.NoContent();
            if ((int)response.StatusCode >= 500) return Results.StatusCode(503);
            if (!response.IsSuccessStatusCode) return Results.Unauthorized();
            var token = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            return Results.Ok(new ConsoleTokens(token.GetProperty("access_token").GetString()!,
                token.GetProperty("refresh_token").GetString()!, token.GetProperty("expires_in").GetInt32(),
                token.TryGetProperty("refresh_expires_in", out var lifetime) ? lifetime.GetInt32() : 0));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return Results.Problem("本地身份服务暂不可用", statusCode: 503);
        }
    }

    private async Task AuthorizeAsync(CancellationToken ct)
    {
        var uri = new Uri(_issuer);
        _http.BaseAddress = new Uri(uri.GetLeftPart(UriPartial.Authority) + uri.AbsolutePath.Replace("/realms/", "/admin/realms/") + "/");
        var secret = await secrets.ResolveAsync(config["Console:UserAdminSecretRef"]
            ?? throw new InvalidOperationException("Missing user administration client"), ct);
        using var response = await _http.PostAsync(_issuer + "/protocol/openid-connect/token",
            new FormUrlEncodedContent(new Dictionary<string,string> {
                ["grant_type"] = "client_credentials", ["client_id"] = "trustforge-users", ["client_secret"] = secret
            }), ct);
        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("access_token").GetString());
    }

    public async Task<IResult> UsersAsync(string? search, int offset, CancellationToken ct)
    {
        await AuthorizeAsync(ct);
        var teams = _managed ? await TeamsAsync(ct) : [];
        var users = await _http.GetFromJsonAsync<JsonElement[]>($"users?first={Math.Max(offset, 0)}&max=21&search={Uri.EscapeDataString(search ?? "")}", ct);
        var rows = await Task.WhenAll(users!.Take(20).Select(async u =>
        {
            var id = u.GetProperty("id").GetGuid();
            var roles = await _http.GetFromJsonAsync<JsonElement[]>($"users/{id}/role-mappings/realm", ct);
            var groups = teams.Length == 0 ? [] : await _http.GetFromJsonAsync<JsonElement[]>($"users/{id}/groups?max=1000", ct);
            return new { id, username = u.GetProperty("username").GetString(), enabled = u.GetProperty("enabled").GetBoolean(),
                groups = groups!.Select(g => g.GetProperty("id").GetGuid()).Where(g => teams.Any(t => t.Id == g)),
                roles = roles!.Select(r => r.GetProperty("name").GetString()).Where(r => r != null && Roles.Contains(r)) };
        }));
        return Results.Ok(new { rows, more = users!.Length > 20, teams, managed = _managed,
            issuer = _issuer, sso = SsoEnabled });
    }

    private sealed record Team(Guid Id, string Name, string[] Apps);

    private static bool Managed(JsonElement g) =>
        g.GetProperty("path").GetString() == "/" + g.GetProperty("name").GetString()
        && g.GetProperty("name").GetString()!.StartsWith("tf-", StringComparison.Ordinal)
        && g.TryGetProperty("attributes", out var attrs)
        && attrs.TryGetProperty("trustforgeManaged", out var flag)
        && flag.EnumerateArray().Any(v => v.GetString() == "v1");

    private async Task<Team[]> TeamsAsync(CancellationToken ct)
    {
        var result = new List<Team>();
        for (int first=0; ; first+=100)
        {
            var groups = await _http.GetFromJsonAsync<JsonElement[]>(
                $"groups?search=tf-&briefRepresentation=false&first={first}&max=100", ct);
            foreach (var batch in groups!.Where(Managed).Chunk(8))
            {
                result.AddRange(await Task.WhenAll(batch.Select(async g =>
                {
                    var id = g.GetProperty("id").GetGuid();
                    var mappings = await _http.GetFromJsonAsync<JsonElement[]>($"groups/{id}/role-mappings/realm", ct);
                    var roles = mappings!.Select(r => r.GetProperty("name").GetString()).ToHashSet();
                    return new Team(id, g.GetProperty("name").GetString()![3..],
                        Applications.Where(a => roles.Contains(a.Value)).Select(a => a.Key).ToArray());
                })));
            }
            if (groups!.Length < 100) break;
        }
        return result.ToArray();
    }

    public async Task<IResult> CreateTeamAsync(NewTeam body, string? actor, CancellationToken ct)
    {
        if (!_managed || string.IsNullOrWhiteSpace(body.Name) ||
            !System.Text.RegularExpressions.Regex.IsMatch(body.Name, @"\A[\p{L}\p{N}_-]{1,48}\z"))
            return Results.BadRequest(new {error="组名需为 1 至 48 个文字、数字、下划线或短横线"});
        await AuthorizeAsync(ct);
        using var res = await _http.PostAsJsonAsync("groups", new { name="tf-"+body.Name,
            attributes=new { trustforgeManaged=new[]{"v1"} } }, ct);
        if (res.StatusCode == HttpStatusCode.Conflict) return Results.Conflict(new {error="组名已存在"});
        res.EnsureSuccessStatusCode();
        log.LogInformation("Identity group created by {Actor}: {Team}", actor, body.Name);
        return Results.NoContent();
    }

    public async Task<IResult> SetAccessAsync(Guid group, Guid? member, string? app, bool grant, string? actor, CancellationToken ct)
    {
        if (!_managed || !Guid.TryParse(actor, out var current) || current == member ||
            (member is null && (app is null || !Applications.ContainsKey(app)))) return Results.Forbid();
        await AuthorizeAsync(ct);
        var g = await _http.GetFromJsonAsync<JsonElement>($"groups/{group}", ct);
        if (!Managed(g)) return Results.Forbid();
        if (member is Guid user)
        {
            // Never use console groups to join a realm-admin or externally privileged group.
            var mapped = await _http.GetFromJsonAsync<JsonElement>($"groups/{group}/role-mappings", ct);
            if (mapped.TryGetProperty("clientMappings", out var cm) && cm.EnumerateObject().Any()
                || mapped.TryGetProperty("realmMappings", out var rm) && rm.EnumerateArray().Any(r =>
                    r.GetProperty("composite").GetBoolean() || !Applications.ContainsValue(r.GetProperty("name").GetString()!)))
                return Results.Conflict(new {error="组包含外部权限，请在 Keycloak 中核对"});
            var account = await _http.GetFromJsonAsync<JsonElement>($"users/{user}", ct);
            if (account.TryGetProperty("serviceAccountClientId", out _)) return Results.Forbid();
            using var req = new HttpRequestMessage(grant ? HttpMethod.Put : HttpMethod.Delete, $"users/{user}/groups/{group}");
            using var result = await _http.SendAsync(req, ct);
            result.EnsureSuccessStatusCode();
            if (!grant)
            {
                using var logout = await _http.PostAsync($"users/{user}/logout", null, ct);
                if (!logout.IsSuccessStatusCode) return Results.Problem("成员已移除，Keycloak 会话注销失败，请手动注销");
            }
        }
        else
        {
            using var result = await MapRoleAsync($"groups/{group}", Applications[app!], grant, ct);
            result.EnsureSuccessStatusCode();
        }
        log.LogInformation("Identity access actor={Actor} group={Group} member={Member} app={App} grant={Grant}", actor,group,member,app,grant);
        return Results.NoContent();
    }

    public async Task<IResult> CreateAsync(NewUser body, CancellationToken ct)
    {
        if (!System.Net.Mail.MailAddress.TryCreate(body.Email, out _) || string.IsNullOrWhiteSpace(body.Username) || body.Password is not { Length: >= 12 } || !(Roles.Contains(body.Role) || body.Role == "none"))
            return Results.BadRequest(new { error = "请输入用户名、至少 12 位的密码和有效角色" });
        await AuthorizeAsync(ct);
        using var response = await _http.PostAsJsonAsync("users", new {
            username = body.Username.Trim(), enabled = true, firstName = "TrustForge", lastName = "User",
            email = body.Email,
            credentials = new[] { new { type = "password", value = body.Password, temporary = false } }
        }, ct);
        if (response.StatusCode == HttpStatusCode.Conflict) return Results.Conflict(new { error = "用户名已存在" });
        response.EnsureSuccessStatusCode();
        var id = Guid.Parse(response.Headers.Location!.Segments.Last());
        if (body.Role == "none") return Results.NoContent();
        using var grant = await MapRoleAsync($"users/{id}", body.Role, true, ct);
        return grant.IsSuccessStatusCode ? Results.NoContent() : Results.Problem("用户已创建，请在列表中重新分配角色。");
    }

    public async Task<IResult> ChangeAsync(Guid id, UserChange change, string? subject, CancellationToken ct)
    {
        if (!Guid.TryParse(subject, out var current) || current == id) return Results.Forbid();
        await AuthorizeAsync(ct);
        if (change.Enabled is bool enabled)
        {
            using var result = await _http.PutAsJsonAsync($"users/{id}", new { enabled }, ct);
            result.EnsureSuccessStatusCode();
        }
        else if (change.Role is string role && Roles.Contains(role) && change.Grant is bool grant)
        {
            using var result = await MapRoleAsync($"users/{id}", role, grant, ct);
            result.EnsureSuccessStatusCode();
        }
        else return Results.BadRequest();
        return Results.NoContent();
    }

    private async Task<HttpResponseMessage> MapRoleAsync(string target, string role, bool grant, CancellationToken ct)
    {
        var mapping = await _http.GetFromJsonAsync<JsonElement>($"roles/{role}", ct);
        using var request = new HttpRequestMessage(grant ? HttpMethod.Post : HttpMethod.Delete, $"{target}/role-mappings/realm")
            { Content = JsonContent.Create(new[] { mapping }) };
        return await _http.SendAsync(request, ct);
    }
}
