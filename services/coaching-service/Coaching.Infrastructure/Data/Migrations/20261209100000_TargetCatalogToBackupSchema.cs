using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coaching.Infrastructure.Data.Migrations
{
    /// <summary>
    /// ADR-003 B4c-2 (08.12.2026): Koçluk's old target catalog (LGS schools, university programs) and score models leave the
    /// coaching schema. They belong to the curriculum service's target and placement module (B2) and Koçluk reads them through
    /// the shared client (B3). Students' own goals keep only the target's id (their foreign keys went in
    /// <c>GoalTargetsWithoutCatalogLinks</c>). As in B4c the tables are moved whole into <c>coaching_curriculum_backup</c>,
    /// not dropped; Down moves them back. Dropping the backup schema is the manual step of the runbook.
    /// </summary>
    public partial class TargetCatalogToBackupSchema : Migration
    {
        /// <summary>Koçluk's target and score model tables, dependants first.</summary>
        internal static readonly string[] Tables = ["score_model_versions", "score_models", "target_catalog"];

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A table already in the backup schema stops the move: an earlier backup is never overwritten.
            migrationBuilder.Sql($"CREATE SCHEMA IF NOT EXISTS {CurriculumCopyToBackupSchema.BackupSchema};");
            foreach (var table in Tables)
                migrationBuilder.Sql($"ALTER TABLE coaching.{table} SET SCHEMA {CurriculumCopyToBackupSchema.BackupSchema};");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Enumerable.Reverse(Tables))
                migrationBuilder.Sql($"ALTER TABLE {CurriculumCopyToBackupSchema.BackupSchema}.{table} SET SCHEMA coaching;");
        }
    }
}
