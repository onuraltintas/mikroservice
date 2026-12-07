using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Curriculum.Infrastructure.Migrations
{
    /// <summary>
    /// Study data that describes the curriculum moves here from Koçluk (decision 07.12.2026): topic minutes and yield
    /// weight, exam sessions, outcome duration estimates and topic shares. The first import fills them with Koçluk's ids.
    /// </summary>
    public partial class StudyData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "EstimatedMinutes",
                schema: "curriculum",
                table: "topics",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "YieldWeight",
                schema: "curriculum",
                table: "topics",
                type: "integer",
                nullable: false,
                defaultValue: 3);

            migrationBuilder.AddCheckConstraint(
                name: "ck_topic_minutes",
                schema: "curriculum",
                table: "topics",
                sql: "\"EstimatedMinutes\" IS NULL OR \"EstimatedMinutes\" BETWEEN 1 AND 4320");

            migrationBuilder.AddCheckConstraint(
                name: "ck_topic_yield",
                schema: "curriculum",
                table: "topics",
                sql: "\"YieldWeight\" BETWEEN 1 AND 5");

            migrationBuilder.CreateTable(
                name: "exam_sessions",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ExamId = table.Column<Guid>(type: "uuid", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ApplicationStart = table.Column<DateOnly>(type: "date", nullable: true),
                    ApplicationEnd = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_exam_sessions", x => x.Id);
                    table.CheckConstraint("ck_exam_session_application", "(\"ApplicationStart\" IS NULL) = (\"ApplicationEnd\" IS NULL) AND (\"ApplicationEnd\" IS NULL OR (\"ApplicationStart\" <= \"ApplicationEnd\" AND \"ApplicationEnd\" < \"Date\"))");
                    table.ForeignKey(
                        name: "FK_exam_sessions_exams_ExamId",
                        column: x => x.ExamId,
                        principalSchema: "curriculum",
                        principalTable: "exams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "outcome_duration_estimates",
                schema: "curriculum",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OutcomeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    LearningMinutes = table.Column<int>(type: "integer", nullable: false),
                    PracticeMinutes = table.Column<int>(type: "integer", nullable: false),
                    CheckMinutes = table.Column<int>(type: "integer", nullable: false),
                    Method = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Confidence = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Evidence = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsPublished = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outcome_duration_estimates", x => x.Id);
                    table.UniqueConstraint("AK_outcome_duration_estimates_Id_OutcomeId", x => new { x.Id, x.OutcomeId });
                    table.CheckConstraint("ck_outcome_minutes", "\"LearningMinutes\" >= 0 AND \"PracticeMinutes\" >= 0 AND \"CheckMinutes\" >= 0 AND (\"LearningMinutes\"::bigint + \"PracticeMinutes\" + \"CheckMinutes\") BETWEEN 1 AND 4320 AND \"Number\" > 0");
                    table.CheckConstraint("ck_outcome_review", "\"Method\" IN ('OfficialBudgetDraft','ReviewedStudy') AND \"Confidence\" IN ('Low','Medium','High') AND (\"Method\" <> 'ReviewedStudy' OR (\"ReviewedBy\" IS NOT NULL AND \"ReviewedAt\" IS NOT NULL)) AND (NOT \"IsPublished\" OR \"Method\" = 'ReviewedStudy')");
                    table.ForeignKey(
                        name: "FK_outcome_duration_estimates_outcomes_OutcomeId",
                        column: x => x.OutcomeId,
                        principalSchema: "curriculum",
                        principalTable: "outcomes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "topic_outcome_shares",
                schema: "curriculum",
                columns: table => new
                {
                    TopicId = table.Column<Guid>(type: "uuid", nullable: false),
                    OutcomeId = table.Column<Guid>(type: "uuid", nullable: false),
                    EstimateId = table.Column<Guid>(type: "uuid", nullable: false),
                    LearningMinutes = table.Column<int>(type: "integer", nullable: false),
                    PracticeMinutes = table.Column<int>(type: "integer", nullable: false),
                    CheckMinutes = table.Column<int>(type: "integer", nullable: false),
                    ScopeDescription = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_topic_outcome_shares", x => new { x.TopicId, x.OutcomeId, x.EstimateId });
                    table.CheckConstraint("ck_topic_outcome_share_minutes", "\"LearningMinutes\" >= 0 AND \"PracticeMinutes\" >= 0 AND \"CheckMinutes\" >= 0 AND (\"LearningMinutes\"::bigint + \"PracticeMinutes\" + \"CheckMinutes\") BETWEEN 1 AND 4320");
                    table.ForeignKey(
                        name: "FK_topic_outcome_shares_outcome_duration_estimates_EstimateId_~",
                        columns: x => new { x.EstimateId, x.OutcomeId },
                        principalSchema: "curriculum",
                        principalTable: "outcome_duration_estimates",
                        principalColumns: new[] { "Id", "OutcomeId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_topic_outcome_shares_topic_outcomes_TopicId_OutcomeId",
                        columns: x => new { x.TopicId, x.OutcomeId },
                        principalSchema: "curriculum",
                        principalTable: "topic_outcomes",
                        principalColumns: new[] { "TopicId", "OutcomeId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_exam_sessions_ExamId_Date",
                schema: "curriculum",
                table: "exam_sessions",
                columns: new[] { "ExamId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_exam_sessions_ExamId_Label",
                schema: "curriculum",
                table: "exam_sessions",
                columns: new[] { "ExamId", "Label" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_outcome_duration_estimates_OutcomeId_Number",
                schema: "curriculum",
                table: "outcome_duration_estimates",
                columns: new[] { "OutcomeId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_topic_outcome_shares_EstimateId_OutcomeId",
                schema: "curriculum",
                table: "topic_outcome_shares",
                columns: new[] { "EstimateId", "OutcomeId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "topic_outcome_shares", schema: "curriculum");
            migrationBuilder.DropTable(name: "exam_sessions", schema: "curriculum");
            migrationBuilder.DropTable(name: "outcome_duration_estimates", schema: "curriculum");
            migrationBuilder.DropCheckConstraint(name: "ck_topic_minutes", schema: "curriculum", table: "topics");
            migrationBuilder.DropCheckConstraint(name: "ck_topic_yield", schema: "curriculum", table: "topics");
            migrationBuilder.DropColumn(name: "EstimatedMinutes", schema: "curriculum", table: "topics");
            migrationBuilder.DropColumn(name: "YieldWeight", schema: "curriculum", table: "topics");
        }
    }
}
