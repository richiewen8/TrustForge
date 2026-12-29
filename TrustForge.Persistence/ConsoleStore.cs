using Microsoft.EntityFrameworkCore;
using TrustForge.Persistence.ManagedServices;
using TrustForge.Core.ManagedServices;
using TrustForge.Core.Renewal;

namespace TrustForge.Persistence;

public record HealthJob(Guid Id, string State, string? FailureStage, DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt);
public record HealthAlert(string Kind, string Severity, string DeliveryState, DateTimeOffset OccurredAt, int AttemptCount);
public record HealthSnapshot(ManagedService Service, string? Fingerprint, DateTimeOffset? Expires, bool Revoked,
    HealthJob? Latest, HealthJob? LastFailure, HealthJob? Retry, HealthAlert? FailureAlert, HealthAlert? LastAlert);

public sealed class ConsoleStore(IDbContextFactory<TrustForgeDbContext> factory)
{
    public async Task<bool> RepairPolicyAsync(Guid id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.ManagedServices.Where(s => s.Id == id && s.Enabled)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.RenewalEnabled, true)
                .SetProperty(s => s.RenewalLeadTime, TimeSpan.FromDays(30))
                .SetProperty(s => s.UpdatedAt, DateTimeOffset.UtcNow), ct) == 1;
    }

    public async Task<HealthSnapshot?> HealthAsync(Guid id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var s = await db.ManagedServices.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (s == null) return null;
        var active = await db.DeploymentVersions.Where(v => v.ServiceId == id && v.Status == "Active")
            .Select(v => new { v.Fingerprint, v.CertificateNotAfter,
                Revoked = db.CertificateRevocations.Any(r => r.JobId == v.JobId) }).SingleOrDefaultAsync(ct);
        var jobs = db.CertificateJobs.AsNoTracking().Where(j => j.ServiceId == id).OrderByDescending(j => j.CreatedAt);
        var latest = await jobs.FirstOrDefaultAsync(ct);
        var failure = await jobs.FirstOrDefaultAsync(j => j.RequestedBy == CertificateRenewal.RequestedBy &&
            (j.State == "Failed" || j.State == "FailedRolledBack" || j.State == "RollbackFailed"), ct);
        var alerts = db.CertificateAlerts.Where(a => a.ServiceId == id).OrderByDescending(a => a.OccurredAt);
        var lastAlert = await alerts.FirstOrDefaultAsync(ct);
        CertificateJobs.CertificateJobRecord? retry = null;
        CertificateAlerts.CertificateAlertRecord? failureAlert = null;
        if (failure != null)
        {
            var key = failure.IdempotencyKey.Split("-retry-", 2)[0] + $"-retry-{failure.Id:N}";
            retry = await jobs.FirstOrDefaultAsync(j => j.RequestedBy == CertificateRenewal.RequestedBy && j.IdempotencyKey == key, ct);
            failureAlert = await alerts.FirstOrDefaultAsync(a => a.JobId == failure.Id &&
                (a.Kind == "JobFailed" || a.Kind == "DeploymentRolledBack" || a.Kind == "RollbackFailed"), ct);
        }
        static HealthJob? Job(CertificateJobs.CertificateJobRecord? j) => j == null ? null :
            new(j.Id, j.State, j.FailureStage, j.CreatedAt, j.FinishedAt);
        static HealthAlert? Alert(CertificateAlerts.CertificateAlertRecord? a) => a == null ? null :
            new(a.Kind, a.Severity, a.DeliveryState, a.OccurredAt, a.AttemptCount);
        return new(PostgresManagedServiceStore.ToDomain(s), active?.Fingerprint, active?.CertificateNotAfter,
            active?.Revoked ?? false, Job(latest), Job(failure), Job(retry), Alert(failureAlert), Alert(lastAlert));
    }

    public async Task<TrustForge.Core.ManagedServices.ManagedService[]> FindDomainAsync(string domain, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var retired = LifecycleStore.Archives(db).Where(a => a.Retired).Select(a => a.Id);
        var matches = await db.ManagedServices.AsNoTracking().Where(s => !retired.Contains(s.Id))
            .Where(s => s.Sans.Any(name => name.ToLower() == domain)).Take(2).ToListAsync(ct);
        return matches.Select(PostgresManagedServiceStore.ToDomain).ToArray();
    }

    public async Task<object> InventoryAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var services = await db.ManagedServices.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct);
        var certificates = await db.DeploymentVersions.Where(v => v.Status == "Active")
            .Select(v => new {
                v.ServiceId, v.JobId, v.Fingerprint, v.ActivatedAt, v.CertificateNotAfter, v.HealthStatus,
                Revocation = db.CertificateRevocations.Where(r => r.JobId == v.JobId)
                    .OrderByDescending(r => r.RequestedAt).Select(r => r.State).FirstOrDefault()
            }).ToListAsync(ct);
        var jobs = await db.CertificateJobs.OrderByDescending(j => j.CreatedAt).Take(80)
            .Select(j => new { j.Id, j.ServiceId, Automatic = j.RequestedBy == "renewal-scheduler", j.CreatedAt, j.FinishedAt, j.State, j.FailureStage, j.FailureSummary })
            .ToListAsync(ct);
        return new {
            Archives = await LifecycleStore.Archives(db).ToArrayAsync(ct),
            Services = services.Select(PostgresManagedServiceStore.ToDomain),
            Certificates = certificates,
            Jobs = jobs.Select(j => new { j.Id, j.ServiceId, j.Automatic, j.CreatedAt, j.FinishedAt,
                State = j.State.ToString(), j.FailureStage, j.FailureSummary })
        };
    }

    public async Task<bool> ConfigureAsync(Guid id, bool enabled, bool renewal, TimeSpan lead, CancellationToken ct,
        string? name = null, string? owner = null, string? environment = null, DateTimeOffset? updatedAt = null)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM managed_services WHERE id={id} FOR UPDATE",ct);
        if(await LifecycleStore.Archives(db).AnyAsync(a=>a.Id==id,ct)) return false;
        var target = db.ManagedServices.Where(s => s.Id == id);
        if (updatedAt.HasValue) target = target.Where(s => s.UpdatedAt == updatedAt.Value);
        var count = await target.ExecuteUpdateAsync(set => set
            .SetProperty(s => s.Name, s => name ?? s.Name)
            .SetProperty(s => s.Owner, s => owner ?? s.Owner)
            .SetProperty(s => s.Environment, s => environment ?? s.Environment)
            .SetProperty(s => s.Enabled, enabled)
            .SetProperty(s => s.RenewalEnabled, renewal)
            .SetProperty(s => s.RenewalLeadTime, lead)
            .SetProperty(s => s.UpdatedAt, DateTimeOffset.UtcNow), ct);
        await tx.CommitAsync(ct);
        return count == 1;
    }
}
