using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Billing.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SiteManagementProduct : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                schema: "billing",
                table: "products",
                columns: new[] { "Id", "BankTransferApproval", "BusinessSales", "Code", "CreatedAt", "IsActive", "Name", "RequireSubscription", "SortOrder", "StaffSeatsRequired", "UpdatedAt", "UpdatedBy" },
                values: new object[] { new Guid("b1110000-0000-4000-8000-000000000004"), "Manual", true, "site-management", new DateTime(2026, 11, 14, 0, 0, 0, 0, DateTimeKind.Utc), true, "OnAl Site Takip", false, 4, false, null, null });

            migrationBuilder.InsertData(
                schema: "billing",
                table: "entitlements",
                columns: new[] { "Id", "CreatedAt", "HasLimit", "Key", "Name", "ProductId" },
                values: new object[] { new Guid("b1120000-0000-4000-8000-000000000007"), new DateTime(2026, 11, 14, 0, 0, 0, 0, DateTimeKind.Utc), true, "site-management.property", "Site Takip sitesi (daire sınırı)", new Guid("b1110000-0000-4000-8000-000000000004") });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "billing",
                table: "entitlements",
                keyColumn: "Id",
                keyValue: new Guid("b1120000-0000-4000-8000-000000000007"));

            migrationBuilder.DeleteData(
                schema: "billing",
                table: "products",
                keyColumn: "Id",
                keyValue: new Guid("b1110000-0000-4000-8000-000000000004"));
        }
    }
}
