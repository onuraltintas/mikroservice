using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Notification.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TextMessagingNetgsm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "LeaseToken",
                table: "TextMessageDeliveries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LeaseUntil",
                table: "TextMessageDeliveries",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextAttemptAt",
                table: "TextMessageDeliveries",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "ProviderMessageId",
                table: "TextMessageDeliveries",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TextMessagingSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Enabled = table.Column<bool>(type: "boolean", nullable: false),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    UserCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ProtectedPassword = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    SenderName = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TextMessagingSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TextMessageDeliveries_Status_NextAttemptAt",
                table: "TextMessageDeliveries",
                columns: new[] { "Status", "NextAttemptAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TextMessagingSettings");

            migrationBuilder.DropIndex(
                name: "IX_TextMessageDeliveries_Status_NextAttemptAt",
                table: "TextMessageDeliveries");

            migrationBuilder.DropColumn(
                name: "LeaseToken",
                table: "TextMessageDeliveries");

            migrationBuilder.DropColumn(
                name: "LeaseUntil",
                table: "TextMessageDeliveries");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                table: "TextMessageDeliveries");

            migrationBuilder.DropColumn(
                name: "ProviderMessageId",
                table: "TextMessageDeliveries");
        }
    }
}
