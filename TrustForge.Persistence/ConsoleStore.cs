using Microsoft.EntityFrameworkCore;
using TrustForge.Persistence.ManagedServices;

namespace TrustForge.Persistence;

public sealed class ConsoleStore(IDbContextFactory<TrustForgeDbContext> factory)
{
    public async Task<TrustForge.Core.ManagedServices.ManagedService[]> FindDomainAsync(string domain, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var matches = await db.ManagedServices.AsNoTracking()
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
            Services = services.Select(PostgresManagedServiceStore.ToDomain),
            Certificates = certificates,
            Jobs = jobs.Select(j => new { j.Id, j.ServiceId, j.Automatic, j.CreatedAt, j.FinishedAt,
                State = j.State.ToString(), j.FailureStage, j.FailureSummary })
        };
    }

    public async Task<bool> ConfigureAsync(Guid id, bool enabled, bool renewal, TimeSpan lead, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var count = await db.ManagedServices.Where(s => s.Id == id).ExecuteUpdateAsync(set => set
            .SetProperty(s => s.Enabled, enabled)
            .SetProperty(s => s.RenewalEnabled, renewal)
            .SetProperty(s => s.RenewalLeadTime, lead)
            .SetProperty(s => s.UpdatedAt, DateTimeOffset.UtcNow), ct);
        return count == 1;
    }
}
