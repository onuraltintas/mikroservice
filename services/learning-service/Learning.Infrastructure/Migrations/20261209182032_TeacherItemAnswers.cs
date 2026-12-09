using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Learning.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TeacherItemAnswers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "teacher_item_answers",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeacherId = table.Column<Guid>(type: "uuid", nullable: false),
                    TopicId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNo = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Response = table.Column<string>(type: "jsonb", nullable: false),
                    Score = table.Column<double>(type: "double precision", nullable: false),
                    Max = table.Column<double>(type: "double precision", nullable: false),
                    NeedsManual = table.Column<bool>(type: "boolean", nullable: false),
                    FirstCorrect = table.Column<bool>(type: "boolean", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    AnsweredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    GradePercent = table.Column<int>(type: "integer", nullable: true),
                    GradeNote = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    GradedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_teacher_item_answers", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_teacher_item_answers_StudentId_ContentId",
                schema: "learning",
                table: "teacher_item_answers",
                columns: new[] { "StudentId", "ContentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_teacher_item_answers_TeacherId_AnsweredAt",
                schema: "learning",
                table: "teacher_item_answers",
                columns: new[] { "TeacherId", "AnsweredAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "teacher_item_answers",
                schema: "learning");
        }
    }
}
