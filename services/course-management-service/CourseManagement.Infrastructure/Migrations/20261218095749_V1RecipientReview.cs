using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class V1RecipientReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Feedback",
                table: "CourseAssignmentRecipients",
                type: "character varying(3000)",
                maxLength: 3000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReviewedAt",
                table: "CourseAssignmentRecipients",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReviewedByUserId",
                table: "CourseAssignmentRecipients",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Score",
                table: "CourseAssignmentRecipients",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            // Keep existing reviews: they move from the submission to the student's homework record.
            migrationBuilder.Sql(@"
UPDATE ""CourseAssignmentRecipients"" AS r
SET ""Score"" = s.""Score"", ""Feedback"" = s.""Feedback"", ""ReviewedByUserId"" = s.""ReviewedByUserId"", ""ReviewedAt"" = s.""ReviewedAt""
FROM ""CourseAssignmentSubmissions"" AS s
WHERE s.""WorkspaceId"" = r.""WorkspaceId"" AND s.""AssignmentId"" = r.""AssignmentId"" AND s.""StudentId"" = r.""StudentId""
    AND s.""ReviewedAt"" IS NOT NULL;");

            migrationBuilder.DropColumn(
                name: "Feedback",
                table: "CourseAssignmentSubmissions");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                table: "CourseAssignmentSubmissions");

            migrationBuilder.DropColumn(
                name: "ReviewedByUserId",
                table: "CourseAssignmentSubmissions");

            migrationBuilder.DropColumn(
                name: "Score",
                table: "CourseAssignmentSubmissions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Feedback",
                table: "CourseAssignmentSubmissions",
                type: "character varying(3000)",
                maxLength: 3000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReviewedAt",
                table: "CourseAssignmentSubmissions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReviewedByUserId",
                table: "CourseAssignmentSubmissions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Score",
                table: "CourseAssignmentSubmissions",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            // Reviews given without a submission have nowhere to go back to and are dropped.
            migrationBuilder.Sql(@"
UPDATE ""CourseAssignmentSubmissions"" AS s
SET ""Score"" = r.""Score"", ""Feedback"" = r.""Feedback"", ""ReviewedByUserId"" = r.""ReviewedByUserId"", ""ReviewedAt"" = r.""ReviewedAt""
FROM ""CourseAssignmentRecipients"" AS r
WHERE s.""WorkspaceId"" = r.""WorkspaceId"" AND s.""AssignmentId"" = r.""AssignmentId"" AND s.""StudentId"" = r.""StudentId""
    AND r.""ReviewedAt"" IS NOT NULL;");

            migrationBuilder.DropColumn(
                name: "Feedback",
                table: "CourseAssignmentRecipients");

            migrationBuilder.DropColumn(
                name: "ReviewedAt",
                table: "CourseAssignmentRecipients");

            migrationBuilder.DropColumn(
                name: "ReviewedByUserId",
                table: "CourseAssignmentRecipients");

            migrationBuilder.DropColumn(
                name: "Score",
                table: "CourseAssignmentRecipients");
        }
    }
}
