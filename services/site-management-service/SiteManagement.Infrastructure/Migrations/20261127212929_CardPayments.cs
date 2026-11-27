using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SiteManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CardPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ChargeIdsJson",
                table: "PaymentIntents",
                type: "character varying(8000)",
                maxLength: 8000,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<long>(
                name: "CommissionMinorUnits",
                table: "PaymentIntents",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "FailureReason",
                table: "PaymentIntents",
                type: "character varying(320)",
                maxLength: 320,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PayerUserId",
                table: "PaymentIntents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PaymentLedgerEntryId",
                table: "PaymentIntents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderToken",
                table: "PaymentIntents",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "TotalMinorUnits",
                table: "PaymentIntents",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "PropertyCardSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderKey = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    TestMode = table.Column<bool>(type: "boolean", nullable: false),
                    MerchantIdOrApiKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ProtectedSecret = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    ProtectedSalt = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    CommissionPercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    PassCommissionToResident = table.Column<bool>(type: "boolean", nullable: false),
                    MinAmountMinorUnits = table.Column<long>(type: "bigint", nullable: false),
                    SettlementAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PropertyCardSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PropertyCardSettings_PropertyId",
                table: "PropertyCardSettings",
                column: "PropertyId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PropertyCardSettings");

            migrationBuilder.DropColumn(
                name: "ChargeIdsJson",
                table: "PaymentIntents");

            migrationBuilder.DropColumn(
                name: "CommissionMinorUnits",
                table: "PaymentIntents");

            migrationBuilder.DropColumn(
                name: "FailureReason",
                table: "PaymentIntents");

            migrationBuilder.DropColumn(
                name: "PayerUserId",
                table: "PaymentIntents");

            migrationBuilder.DropColumn(
                name: "PaymentLedgerEntryId",
                table: "PaymentIntents");

            migrationBuilder.DropColumn(
                name: "ProviderToken",
                table: "PaymentIntents");

            migrationBuilder.DropColumn(
                name: "TotalMinorUnits",
                table: "PaymentIntents");
        }
    }
}
