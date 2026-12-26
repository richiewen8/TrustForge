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
        services.AddSingleton<ConsoleSessions>();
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
        api.MapGet("/workspace", (ClaimsPrincipal user, HttpContext ctx) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new {
                subject = user.FindFirstValue("sub"),
                name = user.FindFirstValue("preferred_username"),
                email = user.FindFirstValue("email"),
                roles = user.FindAll("role").Select(c => c.Value).Where(r => r is
                    "PlatformAdmin" or "CertificateOperator" or "Auditor" or
                    "tf-access-nextcloud" or "tf-access-stalwart" or "tf-access-technitium").Distinct()
            });
        }).RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireClaim("azp", "tf-portal"));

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
        admin.AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (Exception e) when (e is HttpRequestException or JsonException or IOException or InvalidOperationException or TaskCanceledException)
            {
                return Results.Problem("内网服务请求失败，请检查本地 DNS、身份服务及其授权。", statusCode: 502);
            }
        });
        admin.MapGet("/ca-lifecycle", CaLifecycle.Status);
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
        admin.MapGet("/dns/overview", (DnsServerHostedService dns) => dns.Overview());
        admin.MapPost("/dns/zones", (NewZone body, TechnitiumDnsChallengeProvider dns, IConfiguration config,
            CancellationToken ct) => dns.CreateZoneAsync(body, config, ct));
        admin.MapGet("/dns", (string zone, TechnitiumDnsChallengeProvider dns, CancellationToken ct) =>
            dns.ConsoleRecordsAsync(zone, null, ct));
        admin.MapPost("/dns", (ConsoleRecord record, TechnitiumDnsChallengeProvider dns, CancellationToken ct) =>
            dns.ConsoleRecordsAsync(record.Zone, record, ct));
        admin.MapGet("/users", (string? search, int? offset, ConsoleIdentity identity, CancellationToken ct) =>
            identity.UsersAsync(search, offset ?? 0, ct));
        admin.MapPost("/users", (NewUser body, ConsoleIdentity identity, CancellationToken ct) =>
            identity.CreateAsync(body, ct));
        admin.MapPost("/groups", (NewTeam body, ClaimsPrincipal user, ConsoleIdentity identity, CancellationToken ct) =>
            identity.CreateTeamAsync(body, user.FindFirstValue("sub"), ct));
        admin.MapPut("/users/{id:guid}/membership", (Guid id, Membership body, ClaimsPrincipal user, ConsoleIdentity identity, CancellationToken ct) =>
            identity.SetAccessAsync(body.GroupId, id, null, body.Grant, user.FindFirstValue("sub"), ct));
        admin.MapPut("/groups/{id:guid}/access", (Guid id, AppGrant body, ClaimsPrincipal user, ConsoleIdentity identity, CancellationToken ct) =>
            identity.SetAccessAsync(id, null, body.App, body.Grant, user.FindFirstValue("sub"), ct));
        admin.MapPut("/users/{id:guid}", (Guid id, UserChange body, ClaimsPrincipal user, ConsoleIdentity identity, CancellationToken ct) =>
            identity.ChangeAsync(id, body, user.FindFirstValue("sub"), ct));
    }

    internal sealed record ConsoleSettings(bool Enabled, bool RenewalEnabled, int LeadMinutes,
        string? Name = null, string? Owner = null, string? Environment = null, DateTimeOffset? UpdatedAt = null);
}
