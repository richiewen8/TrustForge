using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace TrustForge.Persistence.Migrations;

[DbContext(typeof(TrustForgeDbContext))]
[Migration("20261227000100_ServiceLifecycle")]
public sealed class ServiceLifecycle : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE service_archives (
            service_id uuid PRIMARY KEY REFERENCES managed_services(id),
            retired boolean NOT NULL,
            renew boolean NOT NULL,
            ttl integer NOT NULL,
            archived_at timestamptz NOT NULL DEFAULT now()
        );
        CREATE TABLE service_events (
            id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            service_id uuid,
            actor text NOT NULL,
            operation text NOT NULL,
            detail text NOT NULL,
            occurred_at timestamptz NOT NULL DEFAULT now()
        );
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE service_events, service_archives;");
}
