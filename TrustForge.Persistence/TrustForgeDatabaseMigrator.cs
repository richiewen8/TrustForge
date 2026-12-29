using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace TrustForge.Persistence;

/// <summary>Applies checked-in EF Core migrations. The host controls when this runs.</summary>
public sealed class TrustForgeDatabaseMigrator(IDbContextFactory<TrustForgeDbContext> contextFactory)
{
    public async Task ApplyAsync(CancellationToken cancellationToken = default)
    {
        await using TrustForgeDbContext db = await contextFactory.CreateDbContextAsync(cancellationToken);
        // Npgsql probes the history table with a SELECT on a blank database.
        // Let the provider create its own table first, without suppressing real errors.
        if (db.Database.IsNpgsql() && await db.GetService<IRelationalDatabaseCreator>().ExistsAsync(cancellationToken))
            await db.GetService<IHistoryRepository>().CreateIfNotExistsAsync(cancellationToken);
        await db.Database.MigrateAsync(cancellationToken);
    }
}
