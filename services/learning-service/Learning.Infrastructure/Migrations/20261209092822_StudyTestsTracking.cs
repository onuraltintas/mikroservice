using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Learning.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class StudyTestsTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "content_ratings",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Stars = table.Column<int>(type: "integer", nullable: false),
                    RatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_content_ratings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "favorites",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TargetId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_favorites", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "study_notes",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    PackageItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    TopicId = table.Column<Guid>(type: "uuid", nullable: false),
                    Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    AtSeconds = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_study_notes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "study_records",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    PackageItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentId = table.Column<Guid>(type: "uuid", nullable: false),
                    TopicId = table.Column<Guid>(type: "uuid", nullable: false),
                    FirstOpenedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastOpenedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PositionSeconds = table.Column<int>(type: "integer", nullable: true),
                    SecondsSpent = table.Column<int>(type: "integer", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_study_records", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "test_sessions",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    TopicId = table.Column<Guid>(type: "uuid", nullable: false),
                    LessonId = table.Column<Guid>(type: "uuid", nullable: false),
                    PackageItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TimeLimitMinutes = table.Column<int>(type: "integer", nullable: true),
                    WrongPenalty = table.Column<double>(type: "double precision", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SubmittedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Score = table.Column<double>(type: "double precision", nullable: false),
                    Max = table.Column<double>(type: "double precision", nullable: false),
                    CorrectCount = table.Column<int>(type: "integer", nullable: false),
                    WrongCount = table.Column<int>(type: "integer", nullable: false),
                    EmptyCount = table.Column<int>(type: "integer", nullable: false),
                    NeedsManual = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_test_sessions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "topic_progress",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    TopicId = table.Column<Guid>(type: "uuid", nullable: false),
                    LessonId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastActivityAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BestScorePercent = table.Column<double>(type: "double precision", nullable: true),
                    LastScorePercent = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_topic_progress", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "test_answers",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Index = table.Column<int>(type: "integer", nullable: false),
                    ContentId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNo = table.Column<int>(type: "integer", nullable: false),
                    Points = table.Column<double>(type: "double precision", nullable: true),
                    ResponseJson = table.Column<string>(type: "jsonb", nullable: true),
                    DurationMs = table.Column<long>(type: "bigint", nullable: true),
                    AnsweredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Score = table.Column<double>(type: "double precision", nullable: true),
                    Max = table.Column<double>(type: "double precision", nullable: true),
                    Outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Flagged = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_test_answers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_test_answers_test_sessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "learning",
                        principalTable: "test_sessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_content_ratings_ContentId",
                schema: "learning",
                table: "content_ratings",
                column: "ContentId");

            migrationBuilder.CreateIndex(
                name: "IX_content_ratings_StudentId_ContentId",
                schema: "learning",
                table: "content_ratings",
                columns: new[] { "StudentId", "ContentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_favorites_StudentId_Kind_TargetId",
                schema: "learning",
                table: "favorites",
                columns: new[] { "StudentId", "Kind", "TargetId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_study_notes_StudentId_PackageItemId",
                schema: "learning",
                table: "study_notes",
                columns: new[] { "StudentId", "PackageItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_study_notes_StudentId_TopicId",
                schema: "learning",
                table: "study_notes",
                columns: new[] { "StudentId", "TopicId" });

            migrationBuilder.CreateIndex(
                name: "IX_study_records_StudentId_PackageItemId",
                schema: "learning",
                table: "study_records",
                columns: new[] { "StudentId", "PackageItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_study_records_StudentId_TopicId",
                schema: "learning",
                table: "study_records",
                columns: new[] { "StudentId", "TopicId" });

            migrationBuilder.CreateIndex(
                name: "IX_test_answers_ContentId",
                schema: "learning",
                table: "test_answers",
                column: "ContentId");

            migrationBuilder.CreateIndex(
                name: "IX_test_answers_SessionId_Index",
                schema: "learning",
                table: "test_answers",
                columns: new[] { "SessionId", "Index" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_test_sessions_StudentId_PackageItemId_Status",
                schema: "learning",
                table: "test_sessions",
                columns: new[] { "StudentId", "PackageItemId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_test_sessions_StudentId_SubmittedAt",
                schema: "learning",
                table: "test_sessions",
                columns: new[] { "StudentId", "SubmittedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_topic_progress_StudentId_LessonId",
                schema: "learning",
                table: "topic_progress",
                columns: new[] { "StudentId", "LessonId" });

            migrationBuilder.CreateIndex(
                name: "IX_topic_progress_StudentId_TopicId",
                schema: "learning",
                table: "topic_progress",
                columns: new[] { "StudentId", "TopicId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "content_ratings",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "favorites",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "study_notes",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "study_records",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "test_answers",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "topic_progress",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "test_sessions",
                schema: "learning");
        }
    }
}
