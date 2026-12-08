using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coaching.Infrastructure.Data.Migrations
{
    /// <summary>
    /// ADR-003 B4c (08.12.2026): Koçluk's old copy of the curriculum leaves the coaching schema. The curriculum service owns the
    /// curriculum and Koçluk reads it through the shared client (B3); nothing in Koçluk reads these tables any more (B4a, B4b).
    /// User decision (08.12.2026, "önce yedek"): each table is first kept in a backup schema. The tables are moved whole
    /// (rows, keys, indexes and constraints) into <c>coaching_curriculum_backup</c>; Down moves them back unchanged. Dropping the
    /// backup schema is a separate, manual step after the release is verified (docs/CURRICULUM_CUTOVER_RUNBOOK.md).
    /// </summary>
    public partial class CurriculumCopyToBackupSchema : Migration
    {
        /// <summary>Koçluk's curriculum tables, dependants first.</summary>
        internal static readonly string[] Tables =
        [
            "study_catalog_topic_outcome_shares",
            "outcome_duration_estimates",
            "study_catalog_topic_outcomes",
            "study_catalog_outcome_sources",
            "study_catalog_yks_scopes",
            "official_curriculum_lesson_bindings",
            "study_catalog_outcomes",
            "official_curriculum_topics",
            "official_curriculum_editions",
            "study_catalog_topics",
            "study_catalog_units",
            "study_catalog_lessons",
            "curriculum_versions",
            "study_catalog_exam_sessions",
            "study_catalog_exams",
            "curriculum_shadow_runs",
            "curriculum_sync_log"
        ];

        public const string BackupSchema = "coaching_curriculum_backup";

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A table already in the backup schema stops the move: an earlier backup is never overwritten.
            migrationBuilder.Sql($"CREATE SCHEMA IF NOT EXISTS {BackupSchema};");
            foreach (var table in Tables)
                migrationBuilder.Sql($"ALTER TABLE coaching.{table} SET SCHEMA {BackupSchema};");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Enumerable.Reverse(Tables))
                migrationBuilder.Sql($"ALTER TABLE {BackupSchema}.{table} SET SCHEMA coaching;");
            migrationBuilder.Sql($"DROP SCHEMA IF EXISTS {BackupSchema};");
        }
    }
}
