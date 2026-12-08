using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Curriculum.Infrastructure.Migrations
{
    /// <summary>
    /// Targets and placement move here from Koçluk (ADR-003 B2, 07.12.2026): university programmes, LGS schools, yearly
    /// score models and their versions. The target import pack fills them with Koçluk's ids.
    /// </summary>
    public partial class Targets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "target_programs",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SourceId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    City = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    District = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ScoreType = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    InstitutionType = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Language = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Field = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Quota = table.Column<int>(type: "integer", nullable: true),
                    Placed = table.Column<int>(type: "integer", nullable: true),
                    MinimumScore = table.Column<decimal>(type: "numeric(12,5)", precision: 12, scale: 5, nullable: true),
                    MaximumScore = table.Column<decimal>(type: "numeric(12,5)", precision: 12, scale: 5, nullable: true),
                    Rank = table.Column<int>(type: "integer", nullable: true),
                    Percentile = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    Scholarship = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    EducationType = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CatalogYear = table.Column<int>(type: "integer", nullable: true),
                    ScoreYear = table.Column<int>(type: "integer", nullable: true),
                    PlacementStage = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    SourceUrl = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    UniversityName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ProgramCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    FacultyName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ProgramType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_target_programs", x => x.Id);
                    table.CheckConstraint("ck_target_program_values", "(\"Quota\" IS NULL OR \"Quota\" >= 0) AND (\"Placed\" IS NULL OR \"Placed\" >= 0) AND (\"Rank\" IS NULL OR \"Rank\" > 0) AND (\"Percentile\" IS NULL OR \"Percentile\" BETWEEN 0 AND 100) AND (\"MinimumScore\" IS NULL OR \"MinimumScore\" >= 0) AND (\"MaximumScore\" IS NULL OR \"MaximumScore\" >= 0) AND (\"MinimumScore\" IS NULL OR \"MaximumScore\" IS NULL OR \"MinimumScore\" <= \"MaximumScore\")");
                    table.CheckConstraint("ck_target_program_year", "(\"CatalogYear\" IS NULL OR \"CatalogYear\" BETWEEN 2026 AND 2100) AND (\"ScoreYear\" IS NULL OR \"ScoreYear\" BETWEEN 1900 AND 2100)");
                    table.CheckConstraint("ck_target_program_degree", "\"ProgramType\" IS NULL OR \"ProgramType\" IN ('Associate','Bachelor')");
                    table.CheckConstraint("ck_target_program_score_type", "\"ScoreType\" IS NULL OR \"ScoreType\" IN ('TYT','SAY','EA','SOZ','YDT')");
                });

            migrationBuilder.CreateTable(
                name: "target_schools",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SourceId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    City = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    District = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ScoreType = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    InstitutionType = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Language = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Field = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Quota = table.Column<int>(type: "integer", nullable: true),
                    Placed = table.Column<int>(type: "integer", nullable: true),
                    MinimumScore = table.Column<decimal>(type: "numeric(12,5)", precision: 12, scale: 5, nullable: true),
                    MaximumScore = table.Column<decimal>(type: "numeric(12,5)", precision: 12, scale: 5, nullable: true),
                    Rank = table.Column<int>(type: "integer", nullable: true),
                    Percentile = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: true),
                    Scholarship = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    EducationType = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CatalogYear = table.Column<int>(type: "integer", nullable: true),
                    ScoreYear = table.Column<int>(type: "integer", nullable: true),
                    PlacementStage = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    SourceUrl = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    ProvinceId = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    DistrictId = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_target_schools", x => x.Id);
                    table.CheckConstraint("ck_target_school_values", "(\"Quota\" IS NULL OR \"Quota\" >= 0) AND (\"Placed\" IS NULL OR \"Placed\" >= 0) AND (\"Rank\" IS NULL OR \"Rank\" > 0) AND (\"Percentile\" IS NULL OR \"Percentile\" BETWEEN 0 AND 100) AND (\"MinimumScore\" IS NULL OR \"MinimumScore\" >= 0) AND (\"MaximumScore\" IS NULL OR \"MaximumScore\" >= 0) AND (\"MinimumScore\" IS NULL OR \"MaximumScore\" IS NULL OR \"MinimumScore\" <= \"MaximumScore\")");
                    table.CheckConstraint("ck_target_school_year", "(\"CatalogYear\" IS NULL OR \"CatalogYear\" BETWEEN 2026 AND 2100) AND (\"ScoreYear\" IS NULL OR \"ScoreYear\" BETWEEN 1900 AND 2100)");
                    table.CheckConstraint("ck_target_school", "\"City\" IS NOT NULL AND \"District\" IS NOT NULL AND \"ScoreType\" = 'LGS' AND (\"MinimumScore\" IS NULL OR \"MinimumScore\" <= 500) AND (\"MaximumScore\" IS NULL OR \"MaximumScore\" <= 500)");
                    table.CheckConstraint("ck_target_school_location_pair", "(\"ProvinceId\" IS NULL AND \"DistrictId\" IS NULL) OR (\"ProvinceId\" IS NOT NULL AND \"DistrictId\" IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "score_models",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    ScoreType = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    BaseScore = table.Column<decimal>(type: "numeric(8,3)", precision: 8, scale: 3, nullable: false),
                    DiplomaWeight = table.Column<decimal>(type: "numeric(6,4)", precision: 6, scale: 4, nullable: false),
                    CoefficientsJson = table.Column<string>(type: "jsonb", nullable: false),
                    RanksJson = table.Column<string>(type: "jsonb", nullable: false),
                    UncertaintyShare = table.Column<decimal>(type: "numeric(6,4)", precision: 6, scale: 4, nullable: false),
                    UncertaintyCap = table.Column<decimal>(type: "numeric(8,3)", precision: 8, scale: 3, nullable: true),
                    ImportedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ImportedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_score_models", x => x.Id);
                    table.CheckConstraint("ck_score_model_type", "\"ScoreType\" IN ('LGS', 'TYT', 'SAY', 'EA', 'SOZ', 'DIL', 'P1', 'P2_TUR', 'P2_IMAT', 'P2_FEN', 'P2_SOS', 'P2_TDE', 'P2_TAR', 'P2_COG', 'P2_MAT', 'P2_FIZ', 'P2_KIM', 'P2_BIO', 'P2_REH', 'P2_SINIF', 'P2_OKUL', 'P2_BED', 'P2_OZEL', 'P2_16', 'P2_17')");
                    table.CheckConstraint("ck_score_model_year", "\"Year\" BETWEEN 2018 AND 2100");
                });

            migrationBuilder.CreateTable(
                name: "score_model_versions",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UploadId = table.Column<Guid>(type: "uuid", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    ScoreType = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Action = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    BaseScore = table.Column<decimal>(type: "numeric(8,3)", precision: 8, scale: 3, nullable: false),
                    DiplomaWeight = table.Column<decimal>(type: "numeric(6,4)", precision: 6, scale: 4, nullable: false),
                    CoefficientsJson = table.Column<string>(type: "jsonb", nullable: false),
                    RanksJson = table.Column<string>(type: "jsonb", nullable: false),
                    UncertaintyShare = table.Column<decimal>(type: "numeric(6,4)", precision: 6, scale: 4, nullable: false),
                    UncertaintyCap = table.Column<decimal>(type: "numeric(8,3)", precision: 8, scale: 3, nullable: true),
                    RankRows = table.Column<int>(type: "integer", nullable: false),
                    FileSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RestoredFromId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_score_model_versions", x => x.Id);
                    table.CheckConstraint("ck_score_model_version_type", "\"ScoreType\" IN ('LGS', 'TYT', 'SAY', 'EA', 'SOZ', 'DIL', 'P1', 'P2_TUR', 'P2_IMAT', 'P2_FEN', 'P2_SOS', 'P2_TDE', 'P2_TAR', 'P2_COG', 'P2_MAT', 'P2_FIZ', 'P2_KIM', 'P2_BIO', 'P2_REH', 'P2_SINIF', 'P2_OKUL', 'P2_BED', 'P2_OZEL', 'P2_16', 'P2_17')");
                    table.CheckConstraint("ck_score_model_version_action", "\"Action\" IN ('Upload', 'Restore', 'Delete')");
                    table.CheckConstraint("ck_score_model_version_year", "\"Year\" BETWEEN 2018 AND 2100");
                });

            migrationBuilder.CreateTable(
                name: "target_audit",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    By = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    EntityId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Label = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Before = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    After = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_target_audit", x => x.Id);
                    table.CheckConstraint("ck_target_audit_kind", "\"Kind\" IN ('Program', 'School', 'ScoreModel')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_target_programs_Source_SourceId",
                schema: "curriculum",
                table: "target_programs",
                columns: new[] { "Source", "SourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_target_programs_ProgramCode",
                schema: "curriculum",
                table: "target_programs",
                column: "ProgramCode",
                unique: true,
                filter: "\"ProgramCode\" IS NOT NULL AND \"IsActive\" = TRUE");

            migrationBuilder.CreateIndex(
                name: "IX_target_programs_IsActive_ScoreType",
                schema: "curriculum",
                table: "target_programs",
                columns: new[] { "IsActive", "ScoreType" });

            migrationBuilder.CreateIndex(
                name: "IX_target_programs_IsActive_City",
                schema: "curriculum",
                table: "target_programs",
                columns: new[] { "IsActive", "City" });

            migrationBuilder.CreateIndex(
                name: "IX_target_schools_Source_SourceId",
                schema: "curriculum",
                table: "target_schools",
                columns: new[] { "Source", "SourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_target_schools_IsActive_City_District",
                schema: "curriculum",
                table: "target_schools",
                columns: new[] { "IsActive", "City", "District" });

            migrationBuilder.CreateIndex(
                name: "IX_score_models_ScoreType_Year",
                schema: "curriculum",
                table: "score_models",
                columns: new[] { "ScoreType", "Year" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_score_model_versions_Year_ScoreType_CreatedAt",
                schema: "curriculum",
                table: "score_model_versions",
                columns: new[] { "Year", "ScoreType", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_score_model_versions_UploadId",
                schema: "curriculum",
                table: "score_model_versions",
                column: "UploadId");

            migrationBuilder.CreateIndex(
                name: "IX_target_audit_Kind_EntityId_At",
                schema: "curriculum",
                table: "target_audit",
                columns: new[] { "Kind", "EntityId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_target_audit_At",
                schema: "curriculum",
                table: "target_audit",
                column: "At");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "target_audit", schema: "curriculum");
            migrationBuilder.DropTable(name: "score_model_versions", schema: "curriculum");
            migrationBuilder.DropTable(name: "score_models", schema: "curriculum");
            migrationBuilder.DropTable(name: "target_schools", schema: "curriculum");
            migrationBuilder.DropTable(name: "target_programs", schema: "curriculum");
        }
    }
}
