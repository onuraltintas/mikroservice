using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SiteManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SiteFiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SharedWithResidents",
                table: "ExpenseRecords",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "PaymentReceiptFiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uuid", nullable: false),
                    LedgerEntryId = table.Column<Guid>(type: "uuid", nullable: false),
                    OriginalFileName = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    StorageRelativePath = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    UploadedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    UploadedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentReceiptFiles", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseRecords_PropertyId_SharedWithResidents",
                table: "ExpenseRecords",
                columns: new[] { "PropertyId", "SharedWithResidents" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentReceiptFiles_LedgerEntryId",
                table: "PaymentReceiptFiles",
                column: "LedgerEntryId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentReceiptFiles_UploadedAtUtc",
                table: "PaymentReceiptFiles",
                column: "UploadedAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PaymentReceiptFiles");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseRecords_PropertyId_SharedWithResidents",
                table: "ExpenseRecords");

            migrationBuilder.DropColumn(
                name: "SharedWithResidents",
                table: "ExpenseRecords");
        }
    }
}
