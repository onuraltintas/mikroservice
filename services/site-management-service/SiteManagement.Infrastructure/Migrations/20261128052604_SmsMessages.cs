using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SiteManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SmsMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SmsBeforeDue",
                table: "Properties",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SmsBroadcast",
                table: "Properties",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "SmsMonthlyLimit",
                table: "Properties",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "SmsOverdue",
                table: "Properties",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SmsPaymentReceived",
                table: "Properties",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SmsOffJson",
                table: "NotificationPreferences",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<bool>(
                name: "Sms",
                table: "Broadcasts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "SmsDispatches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Month = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SmsDispatches", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SmsDispatches_PropertyId_Month",
                table: "SmsDispatches",
                columns: new[] { "PropertyId", "Month" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SmsDispatches");

            migrationBuilder.DropColumn(
                name: "SmsBeforeDue",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "SmsBroadcast",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "SmsMonthlyLimit",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "SmsOverdue",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "SmsPaymentReceived",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "SmsOffJson",
                table: "NotificationPreferences");

            migrationBuilder.DropColumn(
                name: "Sms",
                table: "Broadcasts");
        }
    }
}
