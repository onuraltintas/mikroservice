using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SiteManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PaymentChannels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PaymentReference",
                table: "Units",
                type: "character varying(24)",
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StatementAutoApplyThreshold",
                table: "Properties",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "AccountHolderName",
                table: "FinancialAccounts",
                type: "character varying(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ShowToResidents",
                table: "FinancialAccounts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "LineIndex",
                table: "BankStatementLines",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "MatchScore",
                table: "BankStatementLines",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "MatchedNoticeId",
                table: "BankStatementLines",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PaymentNotices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uuid", nullable: false),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubmittedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    FinancialAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    AmountMinorUnits = table.Column<long>(type: "bigint", nullable: false),
                    TransferDate = table.Column<DateOnly>(type: "date", nullable: false),
                    SenderName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ChargeIdsJson = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    ReceiptPath = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    ReceiptContentType = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    ReceiptFileName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    RejectionReason = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    PaymentLedgerEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                    StatementLineId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentNotices", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Units_PropertyId_PaymentReference",
                table: "Units",
                columns: new[] { "PropertyId", "PaymentReference" },
                unique: true,
                filter: "\"PaymentReference\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentNotices_PropertyId_Status",
                table: "PaymentNotices",
                columns: new[] { "PropertyId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentNotices_PropertyId_UnitId",
                table: "PaymentNotices",
                columns: new[] { "PropertyId", "UnitId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PaymentNotices");

            migrationBuilder.DropIndex(
                name: "IX_Units_PropertyId_PaymentReference",
                table: "Units");

            migrationBuilder.DropColumn(
                name: "PaymentReference",
                table: "Units");

            migrationBuilder.DropColumn(
                name: "StatementAutoApplyThreshold",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "AccountHolderName",
                table: "FinancialAccounts");

            migrationBuilder.DropColumn(
                name: "ShowToResidents",
                table: "FinancialAccounts");

            migrationBuilder.DropColumn(
                name: "LineIndex",
                table: "BankStatementLines");

            migrationBuilder.DropColumn(
                name: "MatchScore",
                table: "BankStatementLines");

            migrationBuilder.DropColumn(
                name: "MatchedNoticeId",
                table: "BankStatementLines");
        }
    }
}
