using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using TrustForge.Core.Security;

namespace TrustForge.Api;

internal sealed record ConsoleLogin(string? Username, string? Password, string? RefreshToken, bool Logout = false);
internal sealed record NewUser(string Username, string Password, string Role, string Email);
internal sealed record UserChange(string? Role, bool? Grant, bool? Enabled);

internal sealed class ConsoleIdentity(IHttpClientFactory clients, IConfiguration config, ISecretResolver secrets)
{
    private static readonly string[] Roles = ["PlatformAdmin", "CertificateOperator", "Auditor"];
    private readonly HttpClient _http = clients.CreateClient("ConsoleIdentity");
    private readonly string _issuer = config["Authentication:Authority"]!.TrimEnd('/');

    public async Task<IResult> LoginAsync(ConsoleLogin input, CancellationToken ct)
    {
        Dictionary<string,string> form = new() { ["client_id"] = "trustforge-cli" };
        if (!string.IsNullOrEmpty(input.RefreshToken))
        {
            form["refresh_token"] = input.RefreshToken;
            if (!input.Logout) form["grant_type"] = "refresh_token";
        }
        else if (!input.Logout && !string.IsNullOrWhiteSpace(input.Username) && !string.IsNullOrEmpty(input.Password))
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
            if (!response.IsSuccessStatusCode) return Results.Unauthorized();
            var token = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            return Results.Ok(new { access = token.GetProperty("access_token").GetString(),
                refresh = token.GetProperty("refresh_token").GetString(), seconds = token.GetProperty("expires_in").GetInt32() });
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
        var users = await _http.GetFromJsonAsync<JsonElement[]>($"users?first={Math.Max(offset, 0)}&max=21&search={Uri.EscapeDataString(search ?? "")}", ct);
        var rows = await Task.WhenAll(users!.Take(20).Select(async u =>
        {
            var id = u.GetProperty("id").GetGuid();
            var roles = await _http.GetFromJsonAsync<JsonElement[]>($"users/{id}/role-mappings/realm", ct);
            return new { id, username = u.GetProperty("username").GetString(), enabled = u.GetProperty("enabled").GetBoolean(),
                roles = roles!.Select(r => r.GetProperty("name").GetString()).Where(r => r != null && Roles.Contains(r)) };
        }));
        return Results.Ok(new { rows, more = users!.Length > 20 });
    }

    public async Task<IResult> CreateAsync(NewUser body, CancellationToken ct)
    {
        if (!System.Net.Mail.MailAddress.TryCreate(body.Email, out _) || string.IsNullOrWhiteSpace(body.Username) || body.Password is not { Length: >= 12 } || !Roles.Contains(body.Role))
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
        using var grant = await AssignAsync(id, body.Role, true, ct);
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
            using var result = await AssignAsync(id, role, grant, ct);
            result.EnsureSuccessStatusCode();
        }
        else return Results.BadRequest();
        return Results.NoContent();
    }

    private async Task<HttpResponseMessage> AssignAsync(Guid id, string role, bool grant, CancellationToken ct)
    {
        var mapping = await _http.GetFromJsonAsync<JsonElement>($"roles/{role}", ct);
        using var request = new HttpRequestMessage(grant ? HttpMethod.Post : HttpMethod.Delete, $"users/{id}/role-mappings/realm")
            { Content = JsonContent.Create(new[] { mapping }) };
        return await _http.SendAsync(request, ct);
    }
}
