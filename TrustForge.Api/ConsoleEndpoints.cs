using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using TrustForge.Core.CertificateJobs;
using TrustForge.Persistence;

namespace TrustForge.Api;

internal static class ConsoleEndpoints
{
    internal static void AddConsoleServices(this IServiceCollection services)
    {
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.AddFixedWindowLimiter("console-login", l =>
            {
                l.Window = TimeSpan.FromMinutes(1);
                l.PermitLimit = 60;
            });
        });
        services.AddHttpClient("ConsoleIdentity", c => c.Timeout = TimeSpan.FromSeconds(12))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddScoped<ConsoleIdentity>();
        services.AddHttpClient("Mailnora", c => c.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false });
        services.AddSingleton<EnterpriseMail>();
        services.AddHostedService<DatabaseMonitor>();
        services.AddSingleton<SignatureSync>();
        services.AddHostedService(p=>p.GetRequiredService<SignatureSync>());
        services.AddHostedService(p=>p.GetRequiredService<EnterpriseMail>());
        services.AddSingleton<ConsoleSessions>();
        services.AddSingleton<MailSecurity>();
        services.AddHostedService(sp=>sp.GetRequiredService<MailSecurity>());
        services.AddScoped<CertificateHealth>();
        services.AddScoped<LifecycleStore>();
        services.AddScoped<ServiceLifecycleManager>();
        services.AddScoped<TechnitiumDnsChallengeProvider>();
        services.PostConfigure<TechnitiumDnsOptions>(TechnitiumDnsChallengeProvider.LoadConsoleZones);
        services.AddHttpClient("ZoneSetup", c => c.Timeout = TimeSpan.FromSeconds(8))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler {
                AllowAutoRedirect = false, UseCookies = false, UseProxy = false
            });
        services.AddScoped<ServerEnrollment>();
        services.AddScoped<EnrollmentChecks>();
        services.AddHostedService<EnrollmentMonitor>();
    }

    internal static void MapConsole(this WebApplication app, RouteGroupBuilder api)
    {
        foreach (var (route, file, mime) in new[] {
            ("/", "index.html", "text/html"), ("/console.css", "console.css", "text/css"),
            ("/favicon.ico", "favicon.svg", "image/svg+xml"),
            ("/console.js", "console.js", "text/javascript") })
        {
            app.MapGet(route, (HttpContext ctx) =>
            {
                var headers = ctx.Response.Headers;
                headers.CacheControl = "no-store";
                headers["X-Content-Type-Options"] = "nosniff";
                headers["Content-Security-Policy"] = "default-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
                return Results.Stream(typeof(ConsoleEndpoints).Assembly.GetManifestResourceStream(
                    $"TrustForge.Api.Console.{file}")!, mime + "; charset=utf-8");
            }).AllowAnonymous();
        }

        api.MapGet("/session/sso", (ConsoleIdentity identity, HttpContext ctx) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return identity.SsoSettings();
        }).AllowAnonymous();

        api.MapPost("/session/browser", (ConsoleLogin body, ConsoleIdentity identity, ConsoleSessions sessions,
            HttpContext ctx, CancellationToken ct) => sessions.Handle(ctx, body, identity, ct))
            .AllowAnonymous().RequireRateLimiting("console-login");
        api.MapPost("/session", (ConsoleLogin body, ConsoleIdentity identity, HttpContext ctx, CancellationToken ct) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return identity.LoginAsync(body, ct);
        }).AllowAnonymous().RequireRateLimiting("console-login");

        api.MapPost("/services/{id:guid}/health", (Guid id, CertificateHealth health, CancellationToken ct) =>
            health.Check(id, ct)).RequireAuthorization("CertificateReader");
        api.MapPost("/services/{id:guid}/health/repair", (Guid id, RepairRequest request, ClaimsPrincipal user,
            CertificateHealth health, CertificateJobCoordinator coordinator, CancellationToken ct) =>
            health.Repair(id, request, user, coordinator, ct)).RequireAuthorization("CertificateOperator");

        api.MapGet("/ca", CaCenter.Status).RequireAuthorization("CertificateReader");

        api.MapPost("/workspace/pair", (HttpContext ctx)=>CaLifecycle.Installer(ctx,true))
            .RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireClaim("azp","tf-portal"));
        api.MapPost("/workspace/installer", (HttpContext ctx)=>CaLifecycle.Installer(ctx))
            .RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireClaim("azp","tf-portal"));
        api.MapGet("/workspace", (ClaimsPrincipal user, HttpContext ctx, SignatureSync signatures, EnterpriseMail mail, PermissionCenter center, IConfiguration configuration) =>
        {
            if(user.IsInRole("tf-access-stalwart") && Guid.TryParse(user.FindFirstValue("sub"),out var id)
                && SignatureSync.State(id) is "sigQueued" or "sigMissing" or "sigUnbound")
                signatures.Request(id,id.ToString(),force:false);
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new {
                subject = user.FindFirstValue("sub"),
                mailbox = Guid.TryParse(user.FindFirstValue("sub"),out var subject) ? mail.Workspace(subject,user.IsInRole("tf-access-stalwart")) : null,
                mailAdminDomain = MailDelegation.WorkspaceDomain(user,center,configuration),
                name = user.FindFirstValue("preferred_username"),
                email = user.FindFirstValue("email"),
                roles = user.FindAll("role").Select(c => c.Value).Where(r => r is
                    "SuperAdmin" or "PlatformAdmin" or "ApplicationAdmin" or "Employee" or "MailboxAdmin" or "DnsAdmin" or "CloudAdmin" or "Inheritance" or "CertificateOperator" or "Auditor" or
                    "tf-access-nextcloud" or "tf-access-stalwart" or "tf-access-technitium").Distinct()
            });
        }).RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireClaim("azp", "tf-portal"));

        api.MapGet("/application-console",(ClaimsPrincipal user,IOptions<TechnitiumDnsOptions> dns)=>Results.Ok(new{
            subject=user.FindFirstValue("sub"),name=user.FindFirstValue("preferred_username"),
            roles=user.FindAll("role").Select(c=>c.Value),
            zones=user.IsInRole("DnsAdmin")?dns.Value.AllowedZones.Where(z=>!string.IsNullOrWhiteSpace(z)):Array.Empty<string>(),
            inventory=new{services=Array.Empty<object>(),certificates=Array.Empty<object>(),jobs=Array.Empty<object>()}
        })).RequireAuthorization(p=>p.RequireRole(PermissionCenter.Applications));
        api.MapGet("/console", async (ClaimsPrincipal user, ConsoleStore store, IOptions<TechnitiumDnsOptions> dns,
            IConfiguration config, EnrollmentChecks checks, CancellationToken ct) => Results.Ok(new {
                subject = user.FindFirstValue("sub"),
                name = user.FindFirstValue("preferred_username"),
                roles = user.FindAll("role").Select(c => c.Value),
                zones = dns.Value.AllowedZones.Where(z => !string.IsNullOrWhiteSpace(z)),
                dnsServers = ServerEnrollment.LocalAddresses(),
                caFingerprint = user.IsInRole("PlatformAdmin") ? checks.CurrentPin() : null,
                checks = user.IsInRole("PlatformAdmin") ? EnrollmentChecks.Reports().ToArray() : [],
                worker = config.GetValue<bool>("CertificateJobs:Worker:Enabled"),
                inventory = await store.InventoryAsync(ct)
            })).RequireAuthorization("CertificateReader");

        api.MapPut("/services/{id:guid}/settings", async (Guid id, ConsoleSettings body, ConsoleStore store, CancellationToken ct) =>
        {
            if (body.LeadMinutes is < 1 or > 525600)
                return Results.BadRequest(new { error = "提前时间必须在 1 分钟到 365 天之间" });
            static bool Invalid(string? value, int max) => value is not null &&
                (string.IsNullOrWhiteSpace(value) || value.Trim().Length > max || value.Any(char.IsControl));
            if (Invalid(body.Name, 128) || Invalid(body.Owner, 256) || Invalid(body.Environment, 64))
                return Results.BadRequest(new { error = "名称、负责人和所属环境不能为空或包含控制字符，长度上限分别为 128、256 和 64。" });
            var saved = await store.ConfigureAsync(id, body.Enabled, body.RenewalEnabled,
                TimeSpan.FromMinutes(body.LeadMinutes), ct, body.Name?.Trim(), body.Owner?.Trim(),
                body.Environment?.Trim(), body.UpdatedAt);
            if (saved) return Results.NoContent();
            return body.UpdatedAt.HasValue
                ? Results.Conflict(new { error = "服务已被修改或删除，请关闭窗口并刷新后再编辑。" })
                : Results.NotFound();
        }).RequireAuthorization("CertificateOperator");

        api.MapGet("/certificate-jobs/{id:guid}/pem", async (Guid id, bool? chain,
            ICertificateJobStore jobs, ICertificateArtifactStore files, CancellationToken ct) =>
        {
            var job = await jobs.FindByIdAsync(id, ct);
            if (job?.CertificateFingerprint is not string fingerprint) return Results.NotFound();
            try
            {
                var bundle = await files.GetAsync(id, ct);
                var certs = new X509Certificate2Collection();
                certs.ImportFromPem(chain == true ? bundle.ChainPem : bundle.LeafCertificatePem);
                try
                {
                    if (certs.Count == 0 || !certs[0].GetCertHashString(HashAlgorithmName.SHA256)
                        .Equals(fingerprint, StringComparison.OrdinalIgnoreCase)) return Results.Conflict();
                    // Re-encode only public certificate blocks, including for full-chain downloads.
                    return Results.File(Encoding.ASCII.GetBytes(certs.ExportCertificatePems()),
                        "application/x-pem-file", $"{id:N}-{(chain == true ? "fullchain" : "leaf")}.pem");
                }
                finally { foreach (var cert in certs) cert.Dispose(); }
            }
            catch (IOException) { return Results.NotFound(); }
            catch (CryptographicException) { return Results.Conflict(); }
        }).RequireAuthorization("CertificateReader");

        var admin = api.MapGroup("/admin").RequireAuthorization(policy => policy.RequireRole("PlatformAdmin"));
        MailDelegation.Map(api,admin);
        admin.MapGet("/databases", (HttpResponse response) => {
            response.Headers.CacheControl="no-store";
            return Results.Ok(DatabaseMonitor.Read());
        });
        admin.AddEndpointFilter(async (context, next) =>
        {
            var http=context.HttpContext;
            if(http.Request.Path.StartsWithSegments("/api/v1/admin/users") &&
               Guid.TryParse(http.Request.RouteValues["id"]?.ToString(),out var target)){
                var center=http.RequestServices.GetRequiredService<PermissionCenter>();
                if(http.Request.Path.Value!.EndsWith("/reissue",StringComparison.OrdinalIgnoreCase) && center.ResetStarted(target))
                    return Results.Conflict(new{error="已进入密码恢复流程，请联系超级管理员"});
                var protection=center.UserProtection(http.User.IsInRole("SuperAdmin"))(target);
                if(protection!=null && http.Request.Path.Value!.TrimEnd('/').EndsWith("/mail-access",StringComparison.OrdinalIgnoreCase))
                    return Results.Conflict(new{error=protection=="super"?"超级管理员账号受保护，请用独立员工账号开通个人邮箱。告警收件人可直接填写已有邮箱。":"请由超级管理员核对该管理员的邮箱授权"});
                if(protection!=null)
                    return Results.Conflict(new{error="请在权限中心先处理受保护的管理员角色"});
            }
            try { return await next(context); }
            catch (Exception e) when (e is HttpRequestException or JsonException or IOException or InvalidOperationException or TaskCanceledException)
            {
                return Results.Problem("内网服务请求失败，请检查本地 DNS、身份服务及其授权。", statusCode: 502);
            }
        });
        admin.MapGet("/permissions",(ClaimsPrincipal user,HttpResponse response,PermissionCenter center)=>center.View(user,response));
        admin.MapPost("/permissions",(PermissionCommand command,ClaimsPrincipal user,ConsoleIdentity kc,PermissionCenter center,CancellationToken ct)=>center.Decide(command,user,kc,ct));
        admin.MapPost("/users/{id:guid}/reset-password",(Guid id,ReissueRequest body,ClaimsPrincipal user,ConsoleIdentity kc,
            PermissionCenter center,HttpResponse response,CancellationToken ct)=>center.Reset(id,body.Username,user,kc,response,ct));
        api.MapGet("/permission-audit",(ClaimsPrincipal user,HttpResponse response,PermissionCenter center)=>center.View(user,response))
           .RequireAuthorization(p=>p.RequireRole("PlatformAdmin","Auditor"));
        var dnsAdmin=api.MapGroup("/admin").RequireAuthorization(p=>p.RequireRole("PlatformAdmin","DnsAdmin"));
        var mailAdmin=api.MapGroup("/admin").RequireAuthorization(p=>p.RequireRole("PlatformAdmin","MailboxAdmin"));
        var cloud=api.MapGroup("/admin/cloud").RequireAuthorization(p=>p.RequireRole("PlatformAdmin","CloudAdmin"));
        cloud.MapGet("",(string? search,int? offset,ConsoleIdentity kc,CancellationToken ct)=>kc.Cloud(search,offset??0,null,false,null,ct));
        cloud.MapPut("/{id:guid}",(Guid id, bool grant,ClaimsPrincipal user,ConsoleIdentity kc,CancellationToken ct)=>
            kc.Cloud(null,0,id,grant,user.FindFirstValue("sub"),ct));
        admin.MapGet("/ca-lifecycle", CaLifecycle.Status);
        admin.MapPost("/ca-first-pin", CaLifecycle.FirstPin)
            .RequireAuthorization(p => p.RequireRole("SuperAdmin"));
        admin.MapGet("/ca-client/{name}", CaLifecycle.Download);
        admin.MapPost("/ca-lifecycle", CaLifecycle.Submit);
        api.MapPost("/endpoint/apply", CaLifecycle.Apply).AllowAnonymous()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(2048));
        api.MapPost("/endpoint", CaLifecycle.Network).AllowAnonymous()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(2048));
        api.MapPost("/ca-agent", CaLifecycle.Report).AllowAnonymous()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(2048));
        admin.MapGet("/services/lifecycle", (ServiceLifecycleManager manager,CancellationToken ct)=>manager.Scan(ct));
        admin.MapPost("/services/lifecycle", (LifecycleCommand command,ServiceLifecycleManager manager,ClaimsPrincipal user,CancellationToken ct)=>
            manager.Run(command,user.FindFirstValue("sub") ?? "admin",ct));
        admin.MapGet("/recovery", RecoveryCenter.Status);
        admin.MapPost("/recovery/{action}", RecoveryCenter.Submit);
        admin.MapPost("/enroll", (EnrollmentRequest request, ClaimsPrincipal user, ServerEnrollment enrollment,
            CancellationToken ct) => enrollment.RunAsync(request, user, ct));
        admin.MapPost("/https-check", async (CheckPair pair, EnrollmentChecks checks, CancellationToken ct) =>
        {
            try
            {
                if (EnrollmentChecks.Reports().Any(r => r.Pair.ServiceId == pair.ServiceId && r.CheckedAt is null))
                    return Results.Conflict(new { error = "该服务正在等待自动验证，请稍后再试" });
                var report = await checks.VerifyAsync(pair, null, ct);
                EnrollmentChecks.Store(report);
                return Results.Ok(report);
            }
            catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
        });
        dnsAdmin.MapGet("/dns/overview", (DnsServerHostedService dns) => dns.Overview());
        admin.MapPost("/dns/zones", (NewZone body, TechnitiumDnsChallengeProvider dns, IConfiguration config,
            CancellationToken ct) => dns.CreateZoneAsync(body, config, ct));
        dnsAdmin.MapGet("/dns", (string zone, TechnitiumDnsChallengeProvider dns, CancellationToken ct) =>
            dns.ConsoleRecordsAsync(zone, null, ct));
        dnsAdmin.MapPost("/dns", (ConsoleRecord record, TechnitiumDnsChallengeProvider dns, CancellationToken ct) =>
            dns.ConsoleRecordsAsync(record.Zone, record, ct));
        admin.MapGet("/mail", (HttpResponse response)=>AdminMail.View(response));
        admin.MapPut("/mail", (MailSettings settings)=>AdminMail.Save(settings));
        admin.MapPost("/mail/test", async (CancellationToken ct)=>{
            try { await AdminMail.TestAsync(ct); return Results.NoContent(); }
            catch(InvalidOperationException ex){ return Results.BadRequest(new {error=ex.Message}); }
        });
        mailAdmin.MapGet("/mail-security",(MailSecurity monitor,HttpResponse response)=>monitor.View(response));
        mailAdmin.MapPost("/mail-security/scan",async (MailSecurity monitor,HttpResponse response,CancellationToken ct)=>{
            await monitor.Scan(ct);
            return monitor.View(response);
        });
        mailAdmin.MapGet("/mailboxes", (string? search, int? offset, EnterpriseMail mail, HttpResponse response) => {
            response.Headers.CacheControl="no-store";
            return mail.List(search,offset);
        });
        admin.MapPost("/mailboxes/diagnose", (EnterpriseMail mail,CancellationToken ct) => mail.Diagnose(ct));
        admin.MapPost("/mailboxes/sync", (EnterpriseMail mail,SignatureSync signatures,ClaimsPrincipal user) => {
            if(!Guid.TryParse(user.FindFirstValue("sub"),out var actor))return Results.Forbid();
            mail.Refresh();
            signatures.Request(Guid.Empty,actor.ToString());
            return Results.Accepted(value: new { queued = true });
        });
        admin.MapGet("/mailboxes/{id:guid}/signature",(Guid id,SignatureSync sync,ClaimsPrincipal user,
            ConsoleIdentity identity,HttpResponse response,CancellationToken ct)=>sync.Edit(id,null,user,identity,response,ct));
        admin.MapPut("/mailboxes/{id:guid}/signature",(Guid id,SignatureEdit body,SignatureSync sync,ClaimsPrincipal user,
            ConsoleIdentity identity,HttpResponse response,CancellationToken ct)=>sync.Edit(id,body,user,identity,response,ct));
        mailAdmin.MapPost("/mailboxes/{id:guid}", (Guid id, MailAction action, EnterpriseMail mail, ClaimsPrincipal user, CancellationToken ct) =>
            !user.IsInRole("PlatformAdmin") && action.Action is not ("create" or "quota" or "freeze" or "restore")
            ? Task.FromResult<IResult>(Results.Forbid()):mail.Change(id,action,user.FindFirstValue("sub"),ct));
        admin.MapGet("/users", (string? search, int? offset, ConsoleIdentity identity, PermissionCenter center, ClaimsPrincipal user, CancellationToken ct) =>
            identity.UsersAsync(search, offset ?? 0, center.UserProtection(user.IsInRole("SuperAdmin")), ct));
        admin.MapPost("/users", (NewUser body, EnterpriseMail mail, ClaimsPrincipal user, ConsoleIdentity identity, HttpResponse response, CancellationToken ct) =>
        {
            response.Headers.CacheControl = "no-store";
            return identity.CreateAsync(body, ct, mail, user.FindFirstValue("sub"));
        });
        admin.MapPost("/users/{id:guid}/mail-access", (Guid id, ReissueRequest body, ClaimsPrincipal user, ConsoleIdentity identity, CancellationToken ct) =>
            identity.RepairMail(id,body,user.FindFirstValue("sub"),ct));
        admin.MapPut("/users/{id:guid}/username", (Guid id, RenameUser body, ClaimsPrincipal user, ConsoleIdentity identity, CancellationToken ct) =>
            identity.ManageAccountAsync(id, body.Username, body.NewUsername, false, user.FindFirstValue("sub"), ct));
        admin.MapDelete("/users/{id:guid}", (Guid id, string username, ClaimsPrincipal user, ConsoleIdentity identity, CancellationToken ct) =>
            identity.ManageAccountAsync(id, username, null, true, user.FindFirstValue("sub"), ct));
        admin.MapPost("/users/{id:guid}/reissue", (Guid id, ReissueRequest body, ClaimsPrincipal user, ConsoleIdentity identity, HttpResponse response, CancellationToken ct) =>
        {
            response.Headers.CacheControl = "no-store";
            return identity.ReissueAsync(id, body.Username, user.FindFirstValue("sub"), ct);
        });
        admin.MapDelete("/groups/{id:guid}", (Guid id, string name, ClaimsPrincipal user, ConsoleIdentity identity, CancellationToken ct) =>
            identity.RemoveTeamAsync(id, name, user.FindFirstValue("sub"), ct));
        admin.MapPost("/groups", (NewTeam body, ClaimsPrincipal user, ConsoleIdentity identity, CancellationToken ct) =>
            identity.CreateTeamAsync(body, user.FindFirstValue("sub"), ct));
        admin.MapPut("/users/{id:guid}/membership", async (Guid id, Membership body, ClaimsPrincipal user, ConsoleIdentity identity, EnterpriseMail mail, SignatureSync signatures, CancellationToken ct) => {
            var result=await identity.SetAccessAsync(body.GroupId, id, null, body.Grant, user.FindFirstValue("sub"), ct);
            if(result is IStatusCodeHttpResult { StatusCode:204 }) {
                mail.Refresh(id);
                signatures.Request(id,user.FindFirstValue("sub")!);
            }
            return result;
        });
        admin.MapPut("/groups/{id:guid}/access", async (Guid id, AppGrant body, ClaimsPrincipal user, ConsoleIdentity identity, EnterpriseMail mail, SignatureSync signatures, CancellationToken ct) => {
            var result=await identity.SetAccessAsync(id, null, body.App, body.Grant, user.FindFirstValue("sub"), ct);
            if(body.App=="stalwart" && result is IStatusCodeHttpResult { StatusCode:204 }) {
                mail.Refresh();
                signatures.Request(Guid.Empty,user.FindFirstValue("sub")!);
            }
            return result;
        });
        admin.MapPut("/users/{id:guid}", async (Guid id, UserChange body, ClaimsPrincipal user, ConsoleIdentity identity, EnterpriseMail mail, CancellationToken ct) => {
            var result=await identity.ChangeAsync(id, body, user.FindFirstValue("sub"), ct);
            if(body.Enabled.HasValue && result is IStatusCodeHttpResult { StatusCode:204 }) mail.Refresh(id);
            return result;
        });
    }

    internal sealed record ConsoleSettings(bool Enabled, bool RenewalEnabled, int LeadMinutes,
        string? Name = null, string? Owner = null, string? Environment = null, DateTimeOffset? UpdatedAt = null);
}
