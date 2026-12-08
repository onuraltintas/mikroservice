using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coaching.Infrastructure.Data.Migrations
{
    /// <summary>
    /// ADR-003, step 4a (change feed, 07.12.2026): Koçluk's place in the curriculum service's change feed, one entry per applied
    /// change set. A new table only; the catalog tables are not touched.
    /// </summary>
    public partial class CurriculumSyncLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "curriculum_sync_log",
                schema: "coaching",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RecordedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    Upserted = table.Column<int>(type: "integer", nullable: false),
                    Deleted = table.Column<int>(type: "integer", nullable: false),
                    Summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_curriculum_sync_log", x => x.Sequence);
                    table.CheckConstraint("ck_curriculum_sync_entry", "\"Kind\" IN ('Start', 'Applied') AND \"Sequence\" >= 0 AND \"Upserted\" >= 0 AND \"Deleted\" >= 0");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "curriculum_sync_log",
                schema: "coaching");
        }
    }
}
