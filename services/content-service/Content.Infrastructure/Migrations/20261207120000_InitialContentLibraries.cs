using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Content.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialContentLibraries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "content");

            migrationBuilder.CreateTable(
                name: "libraries",
                schema: "content",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    OwnerType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    InstitutionId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_libraries", x => x.Id);
                    table.CheckConstraint("ck_library_owner", "(\"OwnerType\" = 'Platform' AND \"InstitutionId\" IS NULL) OR (\"OwnerType\" = 'Institution' AND \"InstitutionId\" IS NOT NULL)");
                });

            migrationBuilder.InsertData(
                schema: "content",
                table: "libraries",
                columns: new[] { "Id", "Code", "CreatedAt", "InstitutionId", "IsActive", "Name", "OwnerType", "UpdatedAt" },
                values: new object[] { new Guid("c0e70000-0000-4000-8000-000000000001"), "eduivme", new DateTime(2026, 12, 7, 0, 0, 0, 0, DateTimeKind.Utc), null, true, "eduivme", "Platform", null });

            migrationBuilder.CreateIndex(
                name: "IX_libraries_Code",
                schema: "content",
                table: "libraries",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_libraries_InstitutionId",
                schema: "content",
                table: "libraries",
                column: "InstitutionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "libraries",
                schema: "content");
        }
    }
}
