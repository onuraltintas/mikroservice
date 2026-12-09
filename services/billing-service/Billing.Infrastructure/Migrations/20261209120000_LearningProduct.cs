using System;
using System.Linq;
using System.Text.Json;
using Billing.Domain;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Billing.Infrastructure.Migrations
{
    /// <summary>
    /// maxöğren (ADR-004): the product, its entitlements and the approved packages. The packages start inactive; the admin
    /// opens the ones whose content is ready.
    /// </summary>
    public partial class LearningProduct : Migration
    {
        private static readonly DateTime SeededAt = new(2026, 11, 14, 0, 0, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime PlansAddedAt = new(2026, 12, 9, 0, 0, 0, 0, DateTimeKind.Utc);

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                schema: "billing",
                table: "products",
                columns: new[] { "Id", "BankTransferApproval", "BusinessSales", "Code", "CreatedAt", "IsActive", "Name", "RequireSubscription", "SortOrder", "StaffSeatsRequired", "UpdatedAt", "UpdatedBy" },
                values: new object[] { BillingSeed.Learning, "Manual", false, "learning", SeededAt, true, "maxöğren", false, 5, false, null, null });

            foreach (var item in LearningCatalog.Entitlements)
            {
                migrationBuilder.InsertData(
                    schema: "billing",
                    table: "entitlements",
                    columns: new[] { "Id", "CreatedAt", "HasLimit", "Key", "Name", "ProductId" },
                    values: new object[] { Guid.Parse(item.Id), SeededAt, false, item.Key, item.Name, BillingSeed.Learning });
            }

            var entitlementIds = LearningCatalog.Entitlements.ToDictionary(item => item.Key, item => Guid.Parse(item.Id));
            foreach (var plan in LearningCatalog.Plans)
            {
                migrationBuilder.InsertData(
                    schema: "billing",
                    table: "plans",
                    columns: new[] { "Id", "Name", "Description", "BuyerType", "Price", "VatRate", "Currency", "DurationDays", "TrialDays", "SeatCount", "ExtraSeatPrice", "IsContactOnly", "IsActive", "IsPublic", "SortOrder", "FeaturesJson", "CreatedBy", "CreatedAt", "UpdatedBy", "UpdatedAt" },
                    values: new object[] { Guid.Parse(plan.Id), plan.Name, plan.Description, plan.BuyerType.ToString(), plan.Price, null, BillingRules.DefaultCurrency, plan.DurationDays, 0, plan.SeatCount, plan.ExtraSeatPrice, false, false, true, plan.SortOrder, JsonSerializer.Serialize(plan.Features), Guid.Empty, PlansAddedAt, null, null });

                var holder = plan.SeatCount is null ? EntitlementHolder.Buyer : EntitlementHolder.SeatHolder;
                for (var index = 0; index < plan.EntitlementKeys.Length; index++)
                {
                    migrationBuilder.InsertData(
                        schema: "billing",
                        table: "plan_entitlements",
                        columns: new[] { "Id", "PlanId", "EntitlementId", "Holder", "LimitValue" },
                        values: new object[] { LearningCatalog.PlanEntitlementId(plan, index), Guid.Parse(plan.Id), entitlementIds[plan.EntitlementKeys[index]], holder.ToString(), null });
                }
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var plan in LearningCatalog.Plans)
            {
                migrationBuilder.Sql($"DELETE FROM billing.plan_entitlements WHERE \"PlanId\" = '{plan.Id}';");
                migrationBuilder.DeleteData(schema: "billing", table: "plans", keyColumn: "Id", keyValue: Guid.Parse(plan.Id));
            }
            foreach (var item in LearningCatalog.Entitlements)
            {
                migrationBuilder.DeleteData(schema: "billing", table: "entitlements", keyColumn: "Id", keyValue: Guid.Parse(item.Id));
            }
            migrationBuilder.DeleteData(schema: "billing", table: "products", keyColumn: "Id", keyValue: BillingSeed.Learning);
        }
    }
}
