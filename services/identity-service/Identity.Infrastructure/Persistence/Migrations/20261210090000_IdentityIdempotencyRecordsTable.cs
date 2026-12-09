using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations;

/// <summary>
/// The table behind the Idempotency-Key of "create institution". Its first migration (20260820200500) carried no
/// [Migration] attribute, so EF never ran it and the table was missing wherever the database was built by migrations
/// (production included): creating an institution failed on the first query. The model snapshot already has the table,
/// so this migration only creates what is missing; it changes nothing where the table was made by hand.
/// </summary>
[DbContext(typeof(IdentityDbContext))]
[Migration("20261210090000_IdentityIdempotencyRecordsTable")]
public partial class IdentityIdempotencyRecordsTable : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS identity."IdempotencyRecords" (
                "Id" uuid NOT NULL,
                "Scope" character varying(150) NOT NULL,
                "Key" character varying(128) NOT NULL,
                "RequestHash" character varying(64) NOT NULL,
                "ResourceId" uuid NOT NULL,
                "CreatedAt" timestamp with time zone NOT NULL,
                "UpdatedAt" timestamp with time zone,
                "CreatedBy" text,
                "UpdatedBy" text,
                CONSTRAINT "PK_IdempotencyRecords" PRIMARY KEY ("Id")
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_IdempotencyRecords_Scope_Key" ON identity."IdempotencyRecords" ("Scope", "Key");
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""DROP TABLE IF EXISTS identity."IdempotencyRecords";""");
}
