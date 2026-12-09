using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Content.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TeacherLibraries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_library_owner",
                schema: "content",
                table: "libraries");

            migrationBuilder.AddColumn<DateTime>(
                name: "ClosedAt",
                schema: "content",
                table: "libraries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerUserId",
                schema: "content",
                table: "libraries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SuggestedAt",
                schema: "content",
                table: "items",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SuggestedBy",
                schema: "content",
                table: "items",
                type: "uuid",
                nullable: true);

            migrationBuilder.UpdateData(
                schema: "content",
                table: "libraries",
                keyColumn: "Id",
                keyValue: new Guid("c0e70000-0000-4000-8000-000000000001"),
                columns: new[] { "ClosedAt", "OwnerUserId" },
                values: new object[] { null, null });

            migrationBuilder.CreateIndex(
                name: "IX_libraries_OwnerUserId",
                schema: "content",
                table: "libraries",
                column: "OwnerUserId",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_library_owner",
                schema: "content",
                table: "libraries",
                sql: "(\"OwnerType\" = 'Platform' AND \"InstitutionId\" IS NULL AND \"OwnerUserId\" IS NULL) OR (\"OwnerType\" = 'Institution' AND \"InstitutionId\" IS NOT NULL AND \"OwnerUserId\" IS NULL) OR (\"OwnerType\" = 'Teacher' AND \"InstitutionId\" IS NULL AND \"OwnerUserId\" IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_libraries_OwnerUserId",
                schema: "content",
                table: "libraries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_library_owner",
                schema: "content",
                table: "libraries");

            migrationBuilder.DropColumn(
                name: "ClosedAt",
                schema: "content",
                table: "libraries");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                schema: "content",
                table: "libraries");

            migrationBuilder.DropColumn(
                name: "SuggestedAt",
                schema: "content",
                table: "items");

            migrationBuilder.DropColumn(
                name: "SuggestedBy",
                schema: "content",
                table: "items");

            migrationBuilder.AddCheckConstraint(
                name: "ck_library_owner",
                schema: "content",
                table: "libraries",
                sql: "(\"OwnerType\" = 'Platform' AND \"InstitutionId\" IS NULL) OR (\"OwnerType\" = 'Institution' AND \"InstitutionId\" IS NOT NULL)");
        }
    }
}
