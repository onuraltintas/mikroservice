using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coaching.Infrastructure.Data.Migrations
{
    /// <summary>
    /// ADR-003, step 3 (shadow mode, 07.12.2026): the results of comparing Koçluk's catalog with the curriculum service's snapshot.
    /// A new table only; the catalog tables are not touched.
    /// </summary>
    public partial class CurriculumShadowRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "curriculum_shadow_runs",
                schema: "coaching",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CurriculumSequence = table.Column<long>(type: "bigint", nullable: true),
                    DifferenceCount = table.Column<int>(type: "integer", nullable: false),
                    Summary = table.Column<string>(type: "jsonb", nullable: false),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_curriculum_shadow_runs", x => x.Id);
                    table.CheckConstraint("ck_curriculum_shadow_outcome", "(\"Outcome\" IN ('Match', 'Differences') AND \"CurriculumSequence\" >= 0 AND \"Error\" IS NULL AND (\"Outcome\" = 'Match') = (\"DifferenceCount\" = 0)) OR (\"Outcome\" = 'Failed' AND \"CurriculumSequence\" IS NULL AND \"DifferenceCount\" = 0 AND \"Error\" IS NOT NULL)");
                    table.CheckConstraint("ck_curriculum_shadow_times", "\"FinishedAt\" >= \"StartedAt\" AND \"DifferenceCount\" >= 0");
                });

            migrationBuilder.CreateIndex(
                name: "IX_curriculum_shadow_runs_StartedAt",
                schema: "coaching",
                table: "curriculum_shadow_runs",
                column: "StartedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "curriculum_shadow_runs",
                schema: "coaching");
        }
    }
}
