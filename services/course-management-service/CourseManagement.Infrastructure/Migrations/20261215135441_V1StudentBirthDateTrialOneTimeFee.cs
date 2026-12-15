using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class V1StudentBirthDateTrialOneTimeFee : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FeeAgreements_WorkspaceId_StudentId_CourseId",
                table: "FeeAgreements");

            migrationBuilder.AddColumn<DateOnly>(
                name: "BirthDate",
                table: "Students",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsTrial",
                table: "Students",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_FeeAgreements_WorkspaceId_StudentId_CourseId",
                table: "FeeAgreements",
                columns: new[] { "WorkspaceId", "StudentId", "CourseId" },
                unique: true,
                filter: "\"IsActive\" = TRUE AND \"Model\" <> 5");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FeeAgreements_WorkspaceId_StudentId_CourseId",
                table: "FeeAgreements");

            migrationBuilder.DropColumn(
                name: "BirthDate",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "IsTrial",
                table: "Students");

            migrationBuilder.CreateIndex(
                name: "IX_FeeAgreements_WorkspaceId_StudentId_CourseId",
                table: "FeeAgreements",
                columns: new[] { "WorkspaceId", "StudentId", "CourseId" },
                unique: true,
                filter: "\"IsActive\" = TRUE");
        }
    }
}
