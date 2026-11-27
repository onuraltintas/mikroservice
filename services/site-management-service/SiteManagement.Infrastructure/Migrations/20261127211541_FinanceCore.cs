using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SiteManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FinanceCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AllocationOrder",
                table: "Properties",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "LastReceiptNumber",
                table: "Properties",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "LateFeeEnabled",
                table: "Properties",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "LateFeeFromDueDate",
                table: "Properties",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "LateFeeGraceDays",
                table: "Properties",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "LateFeeMinimumMinorUnits",
                table: "Properties",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "MidMonthMoveRule",
                table: "Properties",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<bool>(
                name: "OwnerSeesTenantBalance",
                table: "Properties",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ReceiptNumber",
                table: "LedgerEntries",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ChargeBatches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ChargeTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                    RecurringPlanId = table.Column<Guid>(type: "uuid", nullable: true),
                    Period = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    Description = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    Method = table.Column<int>(type: "integer", nullable: false),
                    TotalMinorUnits = table.Column<long>(type: "bigint", nullable: false),
                    LineCount = table.Column<int>(type: "integer", nullable: false),
                    EntryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    PublishedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelReason = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChargeBatches", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Charges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uuid", nullable: false),
                    BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                    UnitOccupancyId = table.Column<Guid>(type: "uuid", nullable: true),
                    DebtorRole = table.Column<int>(type: "integer", nullable: true),
                    DebtorName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    ChargeTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Period = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    Description = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    AmountMinorUnits = table.Column<long>(type: "bigint", nullable: false),
                    PaidMinorUnits = table.Column<long>(type: "bigint", nullable: false),
                    EntryDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    IsLateFee = table.Column<bool>(type: "boolean", nullable: false),
                    LateFeeSourceChargeId = table.Column<Guid>(type: "uuid", nullable: true),
                    LedgerEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CancelledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Charges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ChargeTypes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Color = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Assignment = table.Column<int>(type: "integer", nullable: false),
                    TenantSharePercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    LateFeeApplies = table.Column<bool>(type: "boolean", nullable: false),
                    CardPayable = table.Column<bool>(type: "boolean", nullable: false),
                    IsSystem = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChargeTypes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PaymentAllocations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentLedgerEntryId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChargeId = table.Column<Guid>(type: "uuid", nullable: false),
                    AmountMinorUnits = table.Column<long>(type: "bigint", nullable: false),
                    AllocatedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    IsReleased = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentAllocations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PeriodLocks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Period = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    LockedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    LockedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PeriodLocks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RecurringChargePlans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChargeTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Method = table.Column<int>(type: "integer", nullable: false),
                    AmountMinorUnits = table.Column<long>(type: "bigint", nullable: false),
                    FrequencyMonths = table.Column<int>(type: "integer", nullable: false),
                    CreateDayOfMonth = table.Column<int>(type: "integer", nullable: false),
                    DueDayOfMonth = table.Column<int>(type: "integer", nullable: false),
                    StartPeriod = table.Column<DateOnly>(type: "date", nullable: false),
                    EndPeriod = table.Column<DateOnly>(type: "date", nullable: true),
                    IncludeVacantUnits = table.Column<bool>(type: "boolean", nullable: false),
                    ExcludedUnitIdsJson = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    AutoPublish = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    LastGeneratedPeriod = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecurringChargePlans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "UnitChargeCoefficients",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uuid", nullable: false),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChargeTypeId = table.Column<Guid>(type: "uuid", nullable: true),
                    Coefficient = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UnitChargeCoefficients", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LedgerEntries_ReversalOfEntryId",
                table: "LedgerEntries",
                column: "ReversalOfEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_ChargeBatches_PropertyId_CreatedAtUtc",
                table: "ChargeBatches",
                columns: new[] { "PropertyId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ChargeBatches_RecurringPlanId_Period",
                table: "ChargeBatches",
                columns: new[] { "RecurringPlanId", "Period" },
                unique: true,
                filter: "\"RecurringPlanId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Charges_BatchId",
                table: "Charges",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_Charges_LateFeeSourceChargeId",
                table: "Charges",
                column: "LateFeeSourceChargeId");

            migrationBuilder.CreateIndex(
                name: "IX_Charges_PropertyId_DueDate",
                table: "Charges",
                columns: new[] { "PropertyId", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Charges_PropertyId_UnitId_Status",
                table: "Charges",
                columns: new[] { "PropertyId", "UnitId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Charges_UnitOccupancyId",
                table: "Charges",
                column: "UnitOccupancyId");

            migrationBuilder.CreateIndex(
                name: "IX_ChargeTypes_PropertyId_Code",
                table: "ChargeTypes",
                columns: new[] { "PropertyId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocations_ChargeId",
                table: "PaymentAllocations",
                column: "ChargeId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAllocations_PaymentLedgerEntryId",
                table: "PaymentAllocations",
                column: "PaymentLedgerEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_PeriodLocks_PropertyId_Period",
                table: "PeriodLocks",
                columns: new[] { "PropertyId", "Period" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecurringChargePlans_PropertyId_IsActive",
                table: "RecurringChargePlans",
                columns: new[] { "PropertyId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_UnitChargeCoefficients_PropertyId_UnitId_ChargeTypeId",
                table: "UnitChargeCoefficients",
                columns: new[] { "PropertyId", "UnitId", "ChargeTypeId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChargeBatches");

            migrationBuilder.DropTable(
                name: "Charges");

            migrationBuilder.DropTable(
                name: "ChargeTypes");

            migrationBuilder.DropTable(
                name: "PaymentAllocations");

            migrationBuilder.DropTable(
                name: "PeriodLocks");

            migrationBuilder.DropTable(
                name: "RecurringChargePlans");

            migrationBuilder.DropTable(
                name: "UnitChargeCoefficients");

            migrationBuilder.DropIndex(
                name: "IX_LedgerEntries_ReversalOfEntryId",
                table: "LedgerEntries");

            migrationBuilder.DropColumn(
                name: "AllocationOrder",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "LastReceiptNumber",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "LateFeeEnabled",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "LateFeeFromDueDate",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "LateFeeGraceDays",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "LateFeeMinimumMinorUnits",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "MidMonthMoveRule",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "OwnerSeesTenantBalance",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "ReceiptNumber",
                table: "LedgerEntries");
        }
    }
}
