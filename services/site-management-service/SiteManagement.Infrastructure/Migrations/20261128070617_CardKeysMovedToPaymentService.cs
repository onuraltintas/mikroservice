using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SiteManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CardKeysMovedToPaymentService : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MerchantIdOrApiKey",
                table: "PropertyCardSettings");

            migrationBuilder.DropColumn(
                name: "ProtectedSalt",
                table: "PropertyCardSettings");

            migrationBuilder.DropColumn(
                name: "ProtectedSecret",
                table: "PropertyCardSettings");

            migrationBuilder.DropColumn(
                name: "ProviderKey",
                table: "PropertyCardSettings");

            migrationBuilder.DropColumn(
                name: "TestMode",
                table: "PropertyCardSettings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MerchantIdOrApiKey",
                table: "PropertyCardSettings",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProtectedSalt",
                table: "PropertyCardSettings",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProtectedSecret",
                table: "PropertyCardSettings",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderKey",
                table: "PropertyCardSettings",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "TestMode",
                table: "PropertyCardSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }
    }
}
