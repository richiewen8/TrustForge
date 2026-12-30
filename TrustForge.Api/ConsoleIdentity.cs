using System.Net;
using System.Security.Cryptography;
using System.Net.Http.Headers;
using System.Text.Json;
using TrustForge.Core.Security;

namespace TrustForge.Api;

internal sealed record ConsoleLogin(string? Username, string? Password, string? RefreshToken, bool Logout = false,
    bool Sso = false, string? Code = null, string? Verifier = null, bool Restore = false, bool Portal = false);
internal sealed record ConsoleTokens(string Access, string Refresh, int Seconds, int RefreshSeconds);
internal sealed record RenameUser(string Username, string NewUsername);
internal sealed record ReissueRequest(string Username);
internal sealed record NewUser(string Username, string Role, string Email, bool VerifyCorporateEmail=false, bool? EnableMailbox=null);
internal sealed record UserChange(string? Role, bool? Grant, bool? Enabled);
internal sealed record NewTeam(string Name);
internal sealed record Membership(Guid GroupId, bool Grant);
internal sealed record AppGrant(string App, bool Grant);

internal sealed class ConsoleIdentity(IHttpClientFactory clients, IConfiguration config, ISecretResolver secrets, ILogger<ConsoleIdentity> log, EnterpriseMail? mailSync=null)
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

    internal static bool OnboardingComplete(JsonElement user, bool approved) =>
        approved && user.TryGetProperty("requiredActions", out var actions) && actions.ValueKind == JsonValueKind.Array &&
        !actions.EnumerateArray().Any(a => a.GetString() == "UPDATE_PASSWORD");

    private static bool CanReissue(JsonElement user, bool approved) =>
        !approved && user.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.True &&
        !user.TryGetProperty("serviceAccountClientId", out _) && !user.TryGetProperty("federationLink", out _) &&
        user.TryGetProperty("requiredActions", out var actions) && actions.ValueKind == JsonValueKind.Array &&
        actions.EnumerateArray().Any(a => a.GetString() == "UPDATE_PASSWORD");

    public async Task<IResult> ReissueAsync(Guid id, string username, string? subject, CancellationToken ct)
    {
        if (!Guid.TryParse(subject, out var actor) || actor == id) return Results.Forbid();
        await AuthorizeAsync(ct);
        if(await PermissionUser(id,ct) is not {Roles.Length:0})return Results.Forbid();
        var user = await _http.GetFromJsonAsync<JsonElement>($"users/{id}", ct);
        if (user.GetProperty("id").GetGuid() != id || user.GetProperty("username").GetString() != username ||
            !CanReissue(user, CaLifecycle.ApprovedSubjects().Contains(id.ToString())))
            return Results.Conflict(new { error = "账号已变更、已绑定设备或无需首次改密，请刷新用户列表" });
        var password = InitialPassword();
        using var result = await _http.PutAsJsonAsync($"users/{id}/reset-password",
            new { type = "password", value = password, temporary = true }, ct);
        if (!result.IsSuccessStatusCode)
            return Results.Conflict(new { error = "临时密码重发失败，请核对账号权限和密码策略" });
        log.LogInformation("Onboarding password reissued for {Target} by {Actor}", id, actor);
        return Results.Ok(new { temporaryPassword = password });
    }

    internal async Task<(Guid[] Ids,bool More)> MailPage(int offset, CancellationToken ct)
    {
        if (_http.BaseAddress == null) await AuthorizeAsync(ct);
        var page = await _http.GetFromJsonAsync<JsonElement[]>($"users?first={offset}&max=50",ct);
        return (page!.Where(u => !u.TryGetProperty("serviceAccountClientId",out _)).Select(u=>u.GetProperty("id").GetGuid()).ToArray(),page!.Length==50);
    }

    internal async Task<bool> SolePlatformAdmin(Guid actor,CancellationToken ct)
    {
        bool found=false;
        for(int offset=0;;offset+=50){
            var page=await MailPage(offset,ct);
            foreach(var id in page.Ids){
                if(id==actor){found=true;continue;}
                var person=await PermissionUser(id,ct);
                if(person==null || person.Roles.Contains("PlatformAdmin"))return false;
            }
            if(!page.More)return found;
        }
    }

    internal async Task<string?> PlatformAdminName(Guid id, CancellationToken ct)
    {
        var person=await PermissionUser(id,ct);
        return person is {Enabled:true} && person.Roles.Contains("PlatformAdmin") ? person.Name : null;
    }

    internal async Task<PermissionPerson?> PermissionUser(Guid id,CancellationToken ct)
    {
        if(!_managed)return null;
        if (_http.BaseAddress == null) await AuthorizeAsync(ct);
        using var response=await _http.GetAsync($"users/{id}",ct);
        if(!response.IsSuccessStatusCode)return null;
        var u=await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if(u.GetProperty("id").GetGuid()!=id ||
           u.TryGetProperty("serviceAccountClientId",out _))return null;
        var roles=await _http.GetFromJsonAsync<JsonElement[]>($"users/{id}/role-mappings/realm/composite",ct);
        return new(id,u.GetProperty("username").GetString()!,u.GetProperty("enabled").GetBoolean(),
            roles!.Select(r=>r.GetProperty("name").GetString()!).Where(Roles.Contains).ToArray());
    }

    internal async Task<string?> ResetEmployee(Guid id,string username,CancellationToken ct)
    {
        var person=await PermissionUser(id,ct);
        if(person is not {Enabled:true} || person.Name!=username || person.Roles.Length!=0)return null;
        var u=await _http.GetFromJsonAsync<JsonElement>($"users/{id}",ct);
        if(u.TryGetProperty("federationLink",out _) || u.TryGetProperty("serviceAccountClientId",out _)
            || u.GetProperty("username").GetString()!=username)return null;
        using var logout=await _http.PostAsync($"users/{id}/logout",null,ct);
        logout.EnsureSuccessStatusCode();
        var password=InitialPassword();
        using var reset=await _http.PutAsJsonAsync($"users/{id}/reset-password",
            new{type="password",value=password,temporary=true},ct);
        reset.EnsureSuccessStatusCode();
        return password;
    }

    internal async Task SetApprovedRole(Guid id,string role,bool grant,CancellationToken ct)
    {
        if(!Roles.Contains(role))throw new InvalidOperationException();
        using var result=await MapRoleAsync($"users/{id}",role,grant,ct);
        result.EnsureSuccessStatusCode();
        var updated=await PermissionUser(id,ct);
        if(updated==null || updated.Roles.Contains(role)!=grant)
            throw new InvalidOperationException("Check inherited role");
        if(!grant){
            using var logout=await _http.PostAsync($"users/{id}/logout",null,ct);
            logout.EnsureSuccessStatusCode();
        }
    }

    internal async Task<MailEmployee?> MailEmployeeAsync(Guid id, CancellationToken ct)
    {
        if (_http.BaseAddress == null) await AuthorizeAsync(ct);
        using var response = await _http.GetAsync($"users/{id}",ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var u = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (u.GetProperty("id").GetGuid()!=id || u.TryGetProperty("serviceAccountClientId",out _))
            throw new MailProblem("protected");
        var enabled = u.GetProperty("enabled").GetBoolean();
        var roles = enabled ? await _http.GetFromJsonAsync<JsonElement[]>($"users/{id}/role-mappings/realm/composite",ct) : [];
        return new(id, u.GetProperty("username").GetString()!,
            u.TryGetProperty("email",out var address) ? address.GetString()?.ToLowerInvariant() ?? "" : "",
            u.TryGetProperty("emailVerified",out var verified) && verified.ValueKind == JsonValueKind.True,
            enabled && roles!.Any(r=>r.GetProperty("name").GetString()==Applications["stalwart"]));
    }

    internal async Task<MailEmployee> VerifyEmployeeAsync(MailEmployee expected, CancellationToken ct)
    {
        if (!_managed || !expected.Authorized || expected.Verified ||
            await MailEmployeeAsync(expected.Id,ct) != expected) throw new MailProblem("changed");
        using var response = await _http.PutAsJsonAsync($"users/{expected.Id}",
            new { email=expected.Email, emailVerified=true }, ct);
        response.EnsureSuccessStatusCode();
        var updated=await MailEmployeeAsync(expected.Id,ct);
        if (updated != (expected with {Verified=true})) throw new MailProblem("changed");
        return updated!;
    }

    public async Task<IResult> UsersAsync(string? search, int offset, Func<Guid,string?> protection, CancellationToken ct)
    {
        await AuthorizeAsync(ct);
        var teams = _managed ? await TeamsAsync(ct) : [];
        var approved = CaLifecycle.ApprovedSubjects();
        var configured=_managed && mailSync!=null && File.Exists(MailConfig.FileName);
        var mailGroup=configured ? await DefaultMailGroup(ct) : null;
        var users = await _http.GetFromJsonAsync<JsonElement[]>($"users?briefRepresentation=false&first={Math.Max(offset, 0)}&max=21&search={Uri.EscapeDataString(search ?? "")}", ct);
        var rows = await Task.WhenAll(users!.Take(20).Select(async u =>
        {
            var id = u.GetProperty("id").GetGuid();
            var roles = await _http.GetFromJsonAsync<JsonElement[]>($"users/{id}/role-mappings/realm", ct);
            var groups = teams.Length == 0 ? [] : await _http.GetFromJsonAsync<JsonElement[]>($"users/{id}/groups?max=1000", ct);
            var onboardingComplete = OnboardingComplete(u, approved.Contains(id.ToString()));
            string? mailbox=null;
            if(configured)
            {
                var enabled=u.GetProperty("enabled").GetBoolean() && !u.TryGetProperty("serviceAccountClientId",out _);
                var effective=enabled ? await _http.GetFromJsonAsync<JsonElement[]>($"users/{id}/role-mappings/realm/composite",ct) : [];
                var access=effective!.Any(r=>r.GetProperty("name").GetString()==Applications["stalwart"]);
                var member=groups!.Any(g=>g.GetProperty("id").GetGuid()==mailGroup);
                mailbox=mailSync!.UserStatus(id,enabled,mailGroup.HasValue,member,access);
            }
            return new { id, mailbox, mailProtection=protection(id), onboardingComplete, canReissue = CanReissue(u, approved.Contains(id.ToString())), username = u.GetProperty("username").GetString(), enabled = u.GetProperty("enabled").GetBoolean(),
                groups = groups!.Select(g => g.GetProperty("id").GetGuid()).Where(g => teams.Any(t => t.Id == g)),
                roles = roles!.Select(r => r.GetProperty("name").GetString()).Where(r => r != null && Roles.Contains(r)) };
        }));
        return Results.Ok(new { rows, more = users!.Length > 20, teams, managed = _managed, mailConfigured = _managed && File.Exists(MailConfig.FileName),
            issuer = _issuer, sso = SsoEnabled });
    }

    internal async Task<IResult> Cloud(string? search,int offset,Guid? target,bool grant,string? actor,CancellationToken ct)
    {
        if(!_managed)return Results.Forbid();
        await AuthorizeAsync(ct);
        var group=(await TeamsAsync(ct)).SingleOrDefault(t=>t.Name=="nextcloud" && t.Reserved);
        if(group==null || !group.Apps.SequenceEqual(["nextcloud"]))
            return Results.Conflict(new{error="请先核对 tf-nextcloud 专用组及授权"});
        if(target!=null)return await SetAccessAsync(group.Id,target,null,grant,actor,ct,true);
        var page=await _http.GetFromJsonAsync<JsonElement[]>($"users?first={Math.Max(0,offset)}&max=21&search={Uri.EscapeDataString(search??"")}",ct);
        var rows=await Task.WhenAll(page!.Take(20).Where(u=>!u.TryGetProperty("serviceAccountClientId",out _)).Select(async u=>{
            var id=u.GetProperty("id").GetGuid();
            var groups=await _http.GetFromJsonAsync<JsonElement[]>($"users/{id}/groups?max=1000",ct);
            return new{id,username=u.GetProperty("username").GetString(),member=groups!.Any(g=>g.GetProperty("id").GetGuid()==group.Id)};
        }));
        return Results.Ok(new{rows,more=page!.Length>20});
    }

    private sealed record Team(Guid Id, string Name, string[] Apps, bool Reserved);
    private static bool Reserved(string name) => name is "tf-nextcloud" or "tf-stalwart" or "tf-technitium" or "tf-trustforge";
    private static readonly SemaphoreSlim GroupChanges = new(1,1);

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
                        Applications.Where(a => roles.Contains(a.Value)).Select(a => a.Key).ToArray(),Reserved(g.GetProperty("name").GetString()!));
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

    public async Task<IResult> RemoveTeamAsync(Guid id, string name, string? actor, CancellationToken ct)
    {
        if (!_managed || !Guid.TryParse(actor, out _)) return Results.Forbid();
        await GroupChanges.WaitAsync(ct);
        try
        {
            await AuthorizeAsync(ct);
            var path = $"groups/{id}";
            using var response = await _http.GetAsync(path,ct);
            if (response.StatusCode == HttpStatusCode.NotFound) return Results.NotFound();
            response.EnsureSuccessStatusCode();
            var g = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (!Managed(g) || Reserved(g.GetProperty("name").GetString()!)) return Results.Forbid();
            if (g.GetProperty("name").GetString() != "tf-"+name)
                return Results.Conflict(new { error="组名已变更，请刷新后重试" });
            var defaults = await _http.GetFromJsonAsync<JsonElement[]>("default-groups",ct);
            if (defaults!.Any(d=>d.GetProperty("id").GetGuid()==id))
                return Results.Conflict(new { error="请先从 Keycloak 默认用户组中移除该组" });
            var roles = await _http.GetFromJsonAsync<JsonElement>(path+"/role-mappings",ct);
            if (roles.TryGetProperty("clientMappings",out var clients) && clients.EnumerateObject().Any()
                || roles.TryGetProperty("realmMappings",out var realm) && realm.GetArrayLength()>0)
                return Results.Conflict(new { error="组仍有应用或角色授权，请先撤销授权" });
            var children = await _http.GetFromJsonAsync<JsonElement[]>(path+"/children?max=1",ct);
            if (children!.Length>0) return Results.Conflict(new { error="组内仍有子组，不能移除" });
            var members = await _http.GetFromJsonAsync<JsonElement[]>(path+"/members?max=1",ct);
            if (members!.Length>0) return Results.Conflict(new { error="组内仍有成员，请先调整用户所属组" });
            using var result = await _http.DeleteAsync(path,ct);
            result.EnsureSuccessStatusCode();
            log.LogInformation("Identity group removed actor={Actor} group={Group} name={Name}",actor,id,name);
            return Results.NoContent();
        }
        finally { GroupChanges.Release(); }
    }

    public async Task<IResult> SetAccessAsync(Guid group, Guid? member, string? app, bool grant, string? actor, CancellationToken ct,bool cloudOnly=false)
    {
        await GroupChanges.WaitAsync(ct);
        try { return await ChangeAccessAsync(group, member, app, grant, actor, ct,cloudOnly); }
        finally { GroupChanges.Release(); }
    }

    private async Task<IResult> ChangeAccessAsync(Guid group, Guid? member, string? app, bool grant, string? actor, CancellationToken ct,bool cloudOnly=false)
    {
        if (!_managed || !Guid.TryParse(actor, out var current) || current == member ||
            (member is null && (app is null || !Applications.ContainsKey(app)))) return Results.Forbid();
        if(_http.BaseAddress==null)await AuthorizeAsync(ct);
        var g = await _http.GetFromJsonAsync<JsonElement>($"groups/{group}", ct);
        if (!Managed(g)) return Results.Forbid();
        if(app=="trustforge-web" && grant)return Results.Forbid();
        if (member is Guid user)
        {
            // Never use console groups to join a realm-admin or externally privileged group.
            var mapped = await _http.GetFromJsonAsync<JsonElement>($"groups/{group}/role-mappings", ct);
            if(cloudOnly && (g.GetProperty("name").GetString()!="tf-nextcloud" ||
                !mapped.TryGetProperty("realmMappings",out var only) || only.GetArrayLength()!=1 ||
                only[0].GetProperty("name").GetString()!="tf-access-nextcloud"))return Results.Forbid();
            if(grant && mapped.TryGetProperty("realmMappings",out var maps) &&
               maps.EnumerateArray().Any(r=>r.GetProperty("name").GetString()=="Auditor"))
                return Results.Conflict(new{error="请在统一权限中心单独授予审计员"});
            if (mapped.TryGetProperty("clientMappings", out var cm) && cm.EnumerateObject().Any()
                || mapped.TryGetProperty("realmMappings", out var rm) && rm.EnumerateArray().Any(r =>
                    r.GetProperty("composite").GetBoolean() || !Applications.ContainsValue(r.GetProperty("name").GetString()!)))
                return Results.Conflict(new {error="组包含外部权限，请在 Keycloak 中核对"});
            var account = await _http.GetFromJsonAsync<JsonElement>($"users/{user}", ct);
            if (account.TryGetProperty("serviceAccountClientId", out _)) return Results.Forbid();
            using var req = new HttpRequestMessage(grant ? HttpMethod.Put : HttpMethod.Delete, $"users/{user}/groups/{group}");
            using var result = await _http.SendAsync(req, ct);
            result.EnsureSuccessStatusCode();
            if(g.GetProperty("path").GetString()=="/tf-stalwart")EnterpriseMail.ClearPending(user);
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
        mailSync?.Refresh();
        return Results.NoContent();
    }

    internal static string InitialPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", lower = "abcdefghijkmnopqrstuvwxyz",
            digits = "23456789", symbols = "!@#$%*-_+";
        var chars = RandomNumberGenerator.GetString(upper + lower + digits + symbols, 24).ToCharArray();
        chars[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        chars[1] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        chars[2] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        chars[3] = symbols[RandomNumberGenerator.GetInt32(symbols.Length)];
        RandomNumberGenerator.Shuffle(chars.AsSpan());
        return new string(chars);
    }

    internal static bool MailOnly(JsonElement mapped) =>
        (!mapped.TryGetProperty("clientMappings",out var clients) || !clients.EnumerateObject().Any()) &&
        mapped.TryGetProperty("realmMappings",out var roles) && roles.GetArrayLength()==1 &&
        roles[0].GetProperty("name").GetString()==Applications["stalwart"] &&
        roles[0].GetProperty("composite").ValueKind==JsonValueKind.False;

    private async Task<Guid?> DefaultMailGroup(CancellationToken ct)
    {
        var matches=await _http.GetFromJsonAsync<JsonElement[]>("groups?search=tf-stalwart&exact=true&briefRepresentation=false",ct);
        if(matches is not [var group] || !Managed(group) || group.GetProperty("path").GetString()!="/tf-stalwart") return null;
        var id=group.GetProperty("id").GetGuid();
        return MailOnly(await _http.GetFromJsonAsync<JsonElement>($"groups/{id}/role-mappings",ct)) ? id : null;
    }

    private async Task<bool> MailMember(Guid id,Guid group,CancellationToken ct)
    {
        var groups=await _http.GetFromJsonAsync<JsonElement[]>($"users/{id}/groups?max=1000",ct);
        return groups!.Any(g=>g.GetProperty("id").GetGuid()==group);
    }

    // The Location UUID is authoritative. Never retry a failed create by looking up the username.
    internal async Task<string> EnsureMail(Guid id,Guid group,string name,string address,CancellationToken ct)
    {
        var wrote=false;
        for(var attempt=0;attempt<3;attempt++)
        {
            if(attempt>0)await Task.Delay(200*attempt,ct);
            try
            {
                var person=await MailEmployeeAsync(id,ct);
                if(person==null || person.Username!=name || person.Email!=address.ToLowerInvariant())return "review";
                var member=await MailMember(id,group,ct);
                if(member && person.Authorized)return wrote?"repaired":"confirmed";
                if(!member && attempt<2)
                {
                    if(await DefaultMailGroup(ct)!=group)return "review";
                    var account=await _http.GetFromJsonAsync<JsonElement>($"users/{id}",ct);
                    if(!account.GetProperty("enabled").GetBoolean() || account.TryGetProperty("serviceAccountClientId",out _) ||
                        account.GetProperty("id").GetGuid()!=id || account.GetProperty("username").GetString()!=name ||
                        !string.Equals(account.GetProperty("email").GetString(),address,StringComparison.OrdinalIgnoreCase))return "review";
                    wrote=true;
                    using var result=await _http.PutAsync($"users/{id}/groups/{group}",null,ct);
                    if(!result.IsSuccessStatusCode && (int)result.StatusCode<500 && (int)result.StatusCode!=429)return "review";
                }
            }
            catch(HttpRequestException ex) when(ex.StatusCode==null || (int)ex.StatusCode>=500 || (int)ex.StatusCode==429){}
            catch(TaskCanceledException) when(!ct.IsCancellationRequested){}
        }
        return "unconfirmed";
    }

    public async Task<IResult> RepairMail(Guid id,ReissueRequest body,string? actor,CancellationToken ct)
    {
        if(!_managed || mailSync==null || !Guid.TryParse(actor,out var by) || by==id)return Results.Forbid();
        await GroupChanges.WaitAsync(ct);
        var outcome="blocked";
        try
        {
            var u=await MailEmployeeAsync(id,ct);
            if(u==null || u.Username!=body.Username || await DefaultMailGroup(ct) is not Guid group)
                return Results.Conflict(new{error="请核对用户身份及 Mailnora 专用组权限"});
            var current=await _http.GetFromJsonAsync<JsonElement>($"users/{id}",ct);
            if(!current.GetProperty("enabled").GetBoolean() || current.TryGetProperty("federationLink",out _))
                return Results.Conflict(new{error="请核对账号启用状态和来源"});
            if(u.Authorized && await MailMember(id,group,ct))return Results.NoContent();
            await mailSync.CheckGrant(u,ct);
            outcome=await EnsureMail(id,group,u.Username,u.Email,ct);
            if(outcome is not ("confirmed" or "repaired"))
                return Results.Conflict(new{error="邮箱授权未确认，请刷新并核对专用组和有效角色"});
            EnterpriseMail.ClearPending(id);
            mailSync.Refresh(id);
            return Results.NoContent();
        }
        catch(MailProblem){return Results.Conflict(new{error="请检查邮箱接入、地址归属、历史绑定或冻结状态。未恢复邮箱或修改绑定。"});}
        finally
        {
            GroupChanges.Release();
            log.LogInformation("Mailbox access repair actor={Actor} subject={Subject} result={Result}",actor,id,outcome);
        }
    }

    public async Task<IResult> CreateAsync(NewUser body, CancellationToken ct, EnterpriseMail? mail=null, string? actor=null)
    {
        if(body.Role!="none")return Results.Conflict(new{error="请先创建普通账号，再到统一权限中心申请角色"});
        if (!System.Net.Mail.MailAddress.TryCreate(body.Email, out _) || string.IsNullOrWhiteSpace(body.Username) || !(Roles.Contains(body.Role) || body.Role == "none"))
            return Results.BadRequest(new { error = "请输入用户名、有效邮箱和有效角色" });
        await AuthorizeAsync(ct);
        var enableMail=body.EnableMailbox ?? (_managed && File.Exists(MailConfig.FileName));
        var mailGroup=enableMail && _managed ? await DefaultMailGroup(ct) : null;
        if (enableMail && mailGroup==null)
            return Results.Conflict(new{error="请核对 Mailnora 专用组仅授予邮箱登录权限，或取消勾选企业邮箱"});
        if (body.VerifyCorporateEmail || enableMail)
        {
            if (!_managed || mail==null || !Guid.TryParse(actor,out _)) return Results.Forbid();
            try { await mail.CheckNew(body,ct); }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return Results.Conflict(new {error="请检查邮箱接入、用户名及邮箱占用情况 / Check mail integration, username and address availability"});
            }
        }
        await GroupChanges.WaitAsync(ct);
        try
        {
            if(enableMail && await DefaultMailGroup(ct)!=mailGroup)
                return Results.Conflict(new{error="邮箱组已变更，请刷新"});
            var password = InitialPassword();
            using var response = await _http.PostAsJsonAsync("users", new {
                groups = enableMail ? new[]{"/tf-stalwart"} : Array.Empty<string>(),
                username = body.Username.Trim(), enabled = true, firstName = "TrustForge", lastName = "User",
                email = body.Email, emailVerified=body.VerifyCorporateEmail, requiredActions = new[] { "UPDATE_PASSWORD" },
                credentials = new[] { new { type = "password", value = password, temporary = true } }
            }, ct);
            if (response.StatusCode == HttpStatusCode.Conflict) return Results.Conflict(new { error = "用户名已存在" });
            if (response.StatusCode == HttpStatusCode.BadRequest)
                return Results.BadRequest(new { error = "身份服务拒绝创建，请检查用户资料和域密码策略" });
            response.EnsureSuccessStatusCode();
            string? mailbox=null;
            var created=Guid.TryParse(response.Headers.Location?.OriginalString.TrimEnd('/').Split('/').Last(),out var employeeId);
            if(enableMail)
            {
                mailbox="unconfirmed";
                if(created)
                {
                    try
                    {
                        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                        mailbox=await EnsureMail(employeeId,mailGroup!.Value,body.Username.Trim().ToLowerInvariant(),body.Email,timeout.Token);
                        if(mailbox is "confirmed" or "repaired")mail?.Refresh(employeeId);
                        else EnterpriseMail.MarkPending(employeeId);
                    }
                    catch(Exception ex)
                    {
                        log.LogWarning("Mailbox verification failed subject={Subject} type={Type}",employeeId,ex.GetType().Name);
                        EnterpriseMail.MarkPending(employeeId);
                    }
                }
                log.LogInformation("Mailbox access on onboarding actor={Actor} subject={Subject} result={Result}",actor,employeeId,mailbox);
            }
            if(body.VerifyCorporateEmail)
                log.LogInformation("Corporate mailbox attested actor={Actor} subject={Subject}",actor,employeeId);
            return Results.Ok(new { temporaryPassword = password, assigned=true, mailbox });
        }
        finally { GroupChanges.Release(); }
    }

    public async Task<IResult> ManageAccountAsync(Guid id, string expected, string? replacement, bool delete, string? subject, CancellationToken ct)
    {
        if (!Guid.TryParse(subject, out var actor) || actor == id) return Results.Forbid();
        var name = replacement?.Trim().ToLowerInvariant();
        if (!delete && (name is null || !System.Text.RegularExpressions.Regex.IsMatch(name, @"\A[a-z0-9][a-z0-9._-]{2,63}\z") ||
            name.StartsWith("service-account-", StringComparison.Ordinal) || name == expected))
            return Results.BadRequest(new { error = "请输入不同的新登录名，3–64 位，以字母或数字开头，仅限英文、数字、点、下划线和短横线" });
        await AuthorizeAsync(ct);
        var path = $"users/{id}";
        var user = await _http.GetFromJsonAsync<JsonElement>(path, ct);
        if (user.GetProperty("id").GetGuid()!=id || user.GetProperty("username").GetString()!=expected ||
            user.TryGetProperty("serviceAccountClientId",out _) || user.TryGetProperty("federationLink",out _))
            return Results.Conflict(new { error = "账号已变更或由外部系统管理，请刷新列表" });
        if (delete)
        {
            if (user.GetProperty("enabled").ValueKind!=JsonValueKind.False)
                return Results.Conflict(new { error = "请先停用账号" });
            var roles = await _http.GetFromJsonAsync<JsonElement[]>($"{path}/role-mappings/realm/composite",ct);
            if (roles is null || roles.Any(r=>Roles.Contains(r.GetProperty("name").GetString())))
                return Results.Conflict(new { error = "请先移除直接或继承的平台角色" });
            var groups = await _http.GetFromJsonAsync<JsonElement[]>($"{path}/groups?max=1",ct);
            if (groups is not { Length:0 } || CaLifecycle.HasEnrollment(id.ToString()))
                return Results.Conflict(new { error = "请先移出用户组、注销设备、处理待审批申请并等待配对码失效" });
            using var removed = await _http.DeleteAsync(path,ct);
            removed.EnsureSuccessStatusCode();
            log.LogInformation("Disabled account {Target} deleted by {Actor}", id, actor);
        }
        else
        {
            using var renamed = await _http.PutAsJsonAsync(path,new { username=name },ct);
            if (renamed.StatusCode==HttpStatusCode.Conflict)
                return Results.Conflict(new { error = "登录名已被使用" });
            if (!renamed.IsSuccessStatusCode || (await _http.GetFromJsonAsync<JsonElement>(path,ct)).GetProperty("username").GetString()!=name)
                return Results.Conflict(new { error = "无法确认登录名变更，请刷新并检查 Keycloak 登录名编辑策略" });
            log.LogInformation("Account {Target} renamed by {Actor}",id,actor);
        }
        mailSync?.Refresh();
        return Results.NoContent();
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
        else if(change.Role!=null)return Results.Conflict(new {error="角色变更请在统一权限中心申请双人审批"});
        else return Results.BadRequest();
        mailSync?.Refresh();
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
