using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Curriculum.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialCurriculum : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "curriculum");

            migrationBuilder.CreateTable(
                name: "exams",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_exams", x => x.Id);
                    table.CheckConstraint("ck_exam_order", "\"DisplayOrder\" >= 0");
                });

            migrationBuilder.CreateTable(
                name: "versions",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    VersionLabel = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ValidFromYear = table.Column<int>(type: "integer", nullable: false),
                    ValidToYear = table.Column<int>(type: "integer", nullable: false),
                    Source = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    SourceUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsPublished = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_versions", x => x.Id);
                    table.CheckConstraint("ck_version_years", "\"ValidFromYear\" BETWEEN 2000 AND 2200 AND \"ValidToYear\" BETWEEN \"ValidFromYear\" AND 2200");
                });

            migrationBuilder.CreateTable(
                name: "lessons",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SourceId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    GradeNumber = table.Column<int>(type: "integer", nullable: true),
                    ExamCode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    CurriculumVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lessons", x => x.Id);
                    table.CheckConstraint("ck_lesson_grade", "\"GradeNumber\" IS NULL OR \"GradeNumber\" BETWEEN 1 AND 12");
                    table.ForeignKey(
                        name: "FK_lessons_versions_CurriculumVersionId",
                        column: x => x.CurriculumVersionId,
                        principalSchema: "curriculum",
                        principalTable: "versions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "units",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SourceId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    LessonId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_units", x => x.Id);
                    table.CheckConstraint("ck_unit_order", "\"DisplayOrder\" IS NULL OR \"DisplayOrder\" >= 0");
                    table.ForeignKey(
                        name: "FK_units_lessons_LessonId",
                        column: x => x.LessonId,
                        principalSchema: "curriculum",
                        principalTable: "lessons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "topics",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SourceId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    LessonId = table.Column<Guid>(type: "uuid", nullable: false),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_topics", x => x.Id);
                    table.CheckConstraint("ck_topic_order", "\"DisplayOrder\" IS NULL OR \"DisplayOrder\" >= 0");
                    table.CheckConstraint("ck_topic_parent", "\"ParentId\" IS NULL OR \"ParentId\" <> \"Id\"");
                    table.ForeignKey(
                        name: "FK_topics_lessons_LessonId",
                        column: x => x.LessonId,
                        principalSchema: "curriculum",
                        principalTable: "lessons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_topics_units_UnitId",
                        column: x => x.UnitId,
                        principalSchema: "curriculum",
                        principalTable: "units",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_topics_topics_ParentId",
                        column: x => x.ParentId,
                        principalSchema: "curriculum",
                        principalTable: "topics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "official_editions",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ExamCode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    GradeNumber = table.Column<int>(type: "integer", nullable: true),
                    SubjectName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    AcademicYearStart = table.Column<int>(type: "integer", nullable: false),
                    AcademicYearEnd = table.Column<int>(type: "integer", nullable: false),
                    SourceUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    DocumentSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ScopeEvidenceUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    PackageSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_official_editions", x => x.Id);
                    table.CheckConstraint("ck_edition_scope", "(\"GradeNumber\" IS NULL OR \"GradeNumber\" BETWEEN 1 AND 12) AND \"AcademicYearStart\" BETWEEN 2000 AND 2200 AND \"AcademicYearEnd\" BETWEEN \"AcademicYearStart\" AND 2200");
                });

            migrationBuilder.CreateTable(
                name: "official_topics",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EditionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    OutcomeCount = table.Column<int>(type: "integer", nullable: false),
                    LessonPeriods = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_official_topics", x => x.Id);
                    table.CheckConstraint("ck_official_topic_budget", "\"OutcomeCount\" BETWEEN 1 AND 500 AND (\"LessonPeriods\" IS NULL OR \"LessonPeriods\" BETWEEN 1 AND 500)");
                    table.ForeignKey(
                        name: "FK_official_topics_official_editions_EditionId",
                        column: x => x.EditionId,
                        principalSchema: "curriculum",
                        principalTable: "official_editions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "outcomes",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EditionId = table.Column<Guid>(type: "uuid", nullable: false),
                    OfficialTopicId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentOutcomeId = table.Column<Guid>(type: "uuid", nullable: true),
                    Code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Notes = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    SourcePage = table.Column<int>(type: "integer", nullable: true),
                    SourceKind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SourceUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false),
                    IsArchived = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outcomes", x => x.Id);
                    table.CheckConstraint("ck_outcome_parent", "\"ParentOutcomeId\" IS NULL OR \"ParentOutcomeId\" <> \"Id\"");
                    table.CheckConstraint("ck_outcome_source", "(\"SourcePage\" IS NULL OR \"SourcePage\" > 0) AND \"DisplayOrder\" > 0 AND \"SourceKind\" IN ('Official','ExamSkill') AND (\"SourceKind\" <> 'Official' OR \"SourcePage\" IS NOT NULL) AND (\"SourceKind\" <> 'ExamSkill' OR \"SourceUrl\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_outcomes_official_editions_EditionId",
                        column: x => x.EditionId,
                        principalSchema: "curriculum",
                        principalTable: "official_editions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_outcomes_official_topics_OfficialTopicId",
                        column: x => x.OfficialTopicId,
                        principalSchema: "curriculum",
                        principalTable: "official_topics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_outcomes_outcomes_ParentOutcomeId",
                        column: x => x.ParentOutcomeId,
                        principalSchema: "curriculum",
                        principalTable: "outcomes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "outcome_sources",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OutcomeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Source = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SourceId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outcome_sources", x => x.Id);
                    table.ForeignKey(
                        name: "FK_outcome_sources_outcomes_OutcomeId",
                        column: x => x.OutcomeId,
                        principalSchema: "curriculum",
                        principalTable: "outcomes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "topic_outcomes",
                schema: "curriculum",
                columns: table => new
                {
                    TopicId = table.Column<Guid>(type: "uuid", nullable: false),
                    OutcomeId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsApproved = table.Column<bool>(type: "boolean", nullable: false),
                    IsRejected = table.Column<bool>(type: "boolean", nullable: false),
                    Evidence = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_topic_outcomes", x => new { x.TopicId, x.OutcomeId });
                    table.CheckConstraint("ck_topic_outcome_review_state", "NOT (\"IsApproved\" AND \"IsRejected\")");
                    table.ForeignKey(
                        name: "FK_topic_outcomes_topics_TopicId",
                        column: x => x.TopicId,
                        principalSchema: "curriculum",
                        principalTable: "topics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_topic_outcomes_outcomes_OutcomeId",
                        column: x => x.OutcomeId,
                        principalSchema: "curriculum",
                        principalTable: "outcomes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "yks_scopes",
                schema: "curriculum",
                columns: table => new
                {
                    TopicId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScoreType = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    TestCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ExamCode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ForeignLanguage = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Evidence = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    ExcludedOutcomeIds = table.Column<Guid[]>(type: "uuid[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_yks_scopes", x => new { x.TopicId, x.ScoreType, x.TestCode });
                    table.CheckConstraint("ck_yks_scope", "\"ExamCode\" IN ('TYT','AYT','YDT') AND \"ScoreType\" IN ('TYT','SAY','EA','SOZ','DIL') AND (\"ExamCode\" <> 'AYT' OR \"ScoreType\" IN ('SAY','EA','SOZ')) AND ((\"ExamCode\" = 'YDT' AND \"ScoreType\" = 'DIL' AND \"ForeignLanguage\" IS NOT NULL AND \"ForeignLanguage\" = 'English') OR (\"ExamCode\" <> 'YDT' AND \"ForeignLanguage\" IS NULL))");
                    table.ForeignKey(
                        name: "FK_yks_scopes_topics_TopicId",
                        column: x => x.TopicId,
                        principalSchema: "curriculum",
                        principalTable: "topics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "edition_lesson_bindings",
                schema: "curriculum",
                columns: table => new
                {
                    EditionId = table.Column<Guid>(type: "uuid", nullable: false),
                    LessonId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_edition_lesson_bindings", x => new { x.EditionId, x.LessonId });
                    table.ForeignKey(
                        name: "FK_edition_lesson_bindings_official_editions_EditionId",
                        column: x => x.EditionId,
                        principalSchema: "curriculum",
                        principalTable: "official_editions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_edition_lesson_bindings_lessons_LessonId",
                        column: x => x.LessonId,
                        principalSchema: "curriculum",
                        principalTable: "lessons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "change_sets",
                schema: "curriculum",
                columns: table => new
                {
                    Sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PublishedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    Summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Payload = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_change_sets", x => x.Sequence);
                });

            migrationBuilder.InsertData(
                schema: "curriculum",
                table: "exams",
                columns: new[] { "Id", "Code", "Name", "DisplayOrder", "IsActive" },
                values: new object[,]
                {
                    { new Guid("f0ca1000-0000-4000-8000-000000000001"), "LGS", "Liselere Geçiş Sistemi", 0, true },
                    { new Guid("f0ca1000-0000-4000-8000-000000000002"), "TYT", "Temel Yeterlilik Testi", 1, true },
                    { new Guid("f0ca1000-0000-4000-8000-000000000003"), "AYT", "Alan Yeterlilik Testleri", 2, true },
                    { new Guid("f0ca1000-0000-4000-8000-000000000004"), "YDT", "Yabancı Dil Testi", 3, true },
                    { new Guid("f0ca1000-0000-4000-8000-000000000005"), "TDP", "Temel Destek Paketleri", 4, true }
                });

            migrationBuilder.CreateIndex(
                name: "IX_exams_Code",
                schema: "curriculum",
                table: "exams",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_versions_Code",
                schema: "curriculum",
                table: "versions",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_lessons_Source_SourceId",
                schema: "curriculum",
                table: "lessons",
                columns: new[] { "Source", "SourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_lessons_IsActive_GradeNumber_ExamCode",
                schema: "curriculum",
                table: "lessons",
                columns: new[] { "IsActive", "GradeNumber", "ExamCode" });

            migrationBuilder.CreateIndex(
                name: "IX_lessons_CurriculumVersionId",
                schema: "curriculum",
                table: "lessons",
                column: "CurriculumVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_units_Source_SourceId",
                schema: "curriculum",
                table: "units",
                columns: new[] { "Source", "SourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_units_LessonId",
                schema: "curriculum",
                table: "units",
                column: "LessonId");

            migrationBuilder.CreateIndex(
                name: "IX_topics_Source_SourceId",
                schema: "curriculum",
                table: "topics",
                columns: new[] { "Source", "SourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_topics_LessonId_IsActive_DisplayOrder",
                schema: "curriculum",
                table: "topics",
                columns: new[] { "LessonId", "IsActive", "DisplayOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_topics_UnitId",
                schema: "curriculum",
                table: "topics",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_topics_ParentId",
                schema: "curriculum",
                table: "topics",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_official_editions_Code",
                schema: "curriculum",
                table: "official_editions",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_official_topics_EditionId_Code",
                schema: "curriculum",
                table: "official_topics",
                columns: new[] { "EditionId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_outcomes_EditionId_Code",
                schema: "curriculum",
                table: "outcomes",
                columns: new[] { "EditionId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_outcomes_OfficialTopicId",
                schema: "curriculum",
                table: "outcomes",
                column: "OfficialTopicId");

            migrationBuilder.CreateIndex(
                name: "IX_outcomes_ParentOutcomeId",
                schema: "curriculum",
                table: "outcomes",
                column: "ParentOutcomeId");

            migrationBuilder.CreateIndex(
                name: "IX_outcome_sources_Source_SourceId",
                schema: "curriculum",
                table: "outcome_sources",
                columns: new[] { "Source", "SourceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_outcome_sources_OutcomeId",
                schema: "curriculum",
                table: "outcome_sources",
                column: "OutcomeId");

            migrationBuilder.CreateIndex(
                name: "IX_topic_outcomes_OutcomeId",
                schema: "curriculum",
                table: "topic_outcomes",
                column: "OutcomeId");

            migrationBuilder.CreateIndex(
                name: "IX_yks_scopes_ScoreType_ExamCode_ForeignLanguage",
                schema: "curriculum",
                table: "yks_scopes",
                columns: new[] { "ScoreType", "ExamCode", "ForeignLanguage" });

            migrationBuilder.CreateIndex(
                name: "IX_edition_lesson_bindings_LessonId",
                schema: "curriculum",
                table: "edition_lesson_bindings",
                column: "LessonId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "change_sets",
                schema: "curriculum");

            migrationBuilder.DropTable(
                name: "edition_lesson_bindings",
                schema: "curriculum");

            migrationBuilder.DropTable(
                name: "yks_scopes",
                schema: "curriculum");

            migrationBuilder.DropTable(
                name: "topic_outcomes",
                schema: "curriculum");

            migrationBuilder.DropTable(
                name: "outcome_sources",
                schema: "curriculum");

            migrationBuilder.DropTable(
                name: "outcomes",
                schema: "curriculum");

            migrationBuilder.DropTable(
                name: "official_topics",
                schema: "curriculum");

            migrationBuilder.DropTable(
                name: "official_editions",
                schema: "curriculum");

            migrationBuilder.DropTable(
                name: "topics",
                schema: "curriculum");

            migrationBuilder.DropTable(
                name: "units",
                schema: "curriculum");

            migrationBuilder.DropTable(
                name: "lessons",
                schema: "curriculum");

            migrationBuilder.DropTable(
                name: "versions",
                schema: "curriculum");

            migrationBuilder.DropTable(
                name: "exams",
                schema: "curriculum");
        }
    }
}
