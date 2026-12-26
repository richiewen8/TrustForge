using Microsoft.EntityFrameworkCore;
using TrustForge.Persistence.ManagedServices;
using TrustForge.Core.ManagedServices;

namespace TrustForge.Persistence;

public sealed record ArchiveRow(Guid Id,bool Retired,bool Renew,int Ttl,DateTimeOffset ArchivedAt);
public sealed record ServiceEvent(Guid? ServiceId,string Actor,string Operation,string Detail,DateTimeOffset OccurredAt);
public sealed record ServiceSnapshot(ManagedService Service,ArchiveRow? Archive,bool Busy,bool Shared,bool NeedsRevocation);
public sealed record ServiceUpdate(string Host,int Ttl,string Detail);

public sealed class LifecycleStore(IDbContextFactory<TrustForgeDbContext> factory)
{
    internal static IQueryable<ArchiveRow> Archives(TrustForgeDbContext db) =>
        db.Database.SqlQuery<ArchiveRow>($"""
            SELECT service_id AS "Id", retired AS "Retired", renew AS "Renew", ttl AS "Ttl", archived_at AS "ArchivedAt"
            FROM service_archives
            """);

    public async Task<ServiceEvent[]> Events(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        return await db.Database.SqlQuery<ServiceEvent>($"""
            SELECT service_id AS "ServiceId", actor AS "Actor", operation AS "Operation", detail AS "Detail",
                occurred_at AS "OccurredAt" FROM service_events ORDER BY id DESC LIMIT 50
            """).ToArrayAsync(ct);
    }

    static async Task<ServiceSnapshot[]> Snapshot(TrustForgeDbContext db,CancellationToken ct)
    {
        var services=await db.ManagedServices.AsNoTracking().ToListAsync(ct);
        var archives=await Archives(db).ToDictionaryAsync(a=>a.Id,ct);
        var busy=await db.CertificateJobs.Where(j=>j.FinishedAt==null).Select(j=>j.ServiceId).ToHashSetAsync(ct);
        var active=await db.DeploymentVersions.Where(v=>v.Status=="Active").Select(v=>new {
            v.ServiceId,v.Fingerprint,v.CertificateNotAfter,
            Revoked=db.CertificateRevocations.Any(r=>r.JobId==v.JobId && r.State=="Revoked")
        }).ToListAsync(ct);
        var shared=active.Where(v=>!string.IsNullOrEmpty(v.Fingerprint)).GroupBy(v=>v.Fingerprint)
            .Where(g=>g.Count()>1).SelectMany(g=>g.Select(v=>v.ServiceId)).ToHashSet();
        var needs=active.Where(v=>!v.Revoked && (v.CertificateNotAfter==null || v.CertificateNotAfter>DateTimeOffset.UtcNow))
            .Select(v=>v.ServiceId).ToHashSet();
        return services.Select(s=>new ServiceSnapshot(PostgresManagedServiceStore.ToDomain(s),archives.GetValueOrDefault(s.Id),
            busy.Contains(s.Id),shared.Contains(s.Id),needs.Contains(s.Id))).ToArray();
    }

    public async Task<ServiceSnapshot[]> Scan(CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        return await Snapshot(db,ct);
    }

    // Keep admission of new certificate jobs and edits serialized with lifecycle transitions.
    public async Task Change(Guid? id,string operation,string actor,
        Func<ServiceSnapshot[],Task<ServiceUpdate>> apply,CancellationToken ct)
    {
        await using var db=await factory.CreateDbContextAsync(ct);
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(88100304)",ct);
        if(id.HasValue)
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM managed_services WHERE id={id.Value} FOR UPDATE",ct);
        var all=await Snapshot(db,ct);
        var change=await apply(all);
        if(id is Guid key){
            var row=all.Single(s=>s.Service.Id==key);
            var archive=row.Archive;
            var target=await db.ManagedServices.SingleAsync(s=>s.Id==key,ct);
            if(operation is "archive" or "detach"){
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO service_archives(service_id,retired,renew,ttl)
                    VALUES ({key},false,{target.RenewalEnabled},{change.Ttl})
                    """,ct);
                target.Enabled=target.RenewalEnabled=false;
            }
            if(operation=="retire")
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE service_archives SET retired=true WHERE service_id={key}",ct);
            if(operation=="restore"){
                await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM service_archives WHERE service_id={key}",ct);
                target.Enabled=true;
                target.RenewalEnabled=archive!.Renew;
            }
            target.Host=change.Host;
            target.UpdatedAt=DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO service_events(service_id,actor,operation,detail) VALUES ({id},{actor},{operation},{change.Detail})
            """,ct);
        await tx.CommitAsync(ct);
    }
}
