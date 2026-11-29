using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Site.Infrastructure.Migrations
{
    /// <summary>
    /// 28.11.2026: one contact form, answer, newsletter and newsletter sending for all four sites. Newsletter links are
    /// kept only as SHA-256 digests: maxkampüs' plain tokens become a confirmation digest (waiting addresses) and a way out
    /// (every address), so the links already sent keep working. Then the plain column goes.
    /// </summary>
    public partial class SharedSiteForms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Reply",
                schema: "site",
                table: "contact_messages",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RepliedAt",
                schema: "site",
                table: "contact_messages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RepliedByUserId",
                schema: "site",
                table: "contact_messages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ConfirmationExpiresAt",
                schema: "site",
                table: "subscribers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ConfirmationSentAt",
                schema: "site",
                table: "subscribers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConfirmationTokenHash",
                schema: "site",
                table: "subscribers",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ConsentVersion",
                schema: "site",
                table: "subscribers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ConsentedAt",
                schema: "site",
                table: "subscribers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PrivacyVersion",
                schema: "site",
                table: "subscribers",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "subscriber_tokens",
                schema: "site",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SubscriberId = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_subscriber_tokens", x => x.Id);
                });

            // The digest is SHA-256 of the token's UTF-8 bytes in lower-case hex (SiteForms.HashToken).
            migrationBuilder.Sql("""
                INSERT INTO site.subscriber_tokens ("Id", "SubscriberId", "TokenHash", "CreatedAt")
                SELECT gen_random_uuid(), "Id", encode(sha256(convert_to("Token", 'UTF8')), 'hex'), "CreatedAt"
                FROM site.subscribers;

                UPDATE site.subscribers
                SET "ConfirmationTokenHash" = encode(sha256(convert_to("Token", 'UTF8')), 'hex'),
                    "ConfirmationExpiresAt" = "CreatedAt" + interval '7 days',
                    "ConfirmationSentAt" = "CreatedAt"
                WHERE "Status" = 1;

                UPDATE site.subscribers SET "ConsentedAt" = "CreatedAt";
                """);

            migrationBuilder.DropIndex(
                name: "IX_subscribers_Token",
                schema: "site",
                table: "subscribers");

            migrationBuilder.DropColumn(
                name: "Token",
                schema: "site",
                table: "subscribers");

            migrationBuilder.CreateIndex(
                name: "IX_subscribers_ConfirmationTokenHash",
                schema: "site",
                table: "subscribers",
                column: "ConfirmationTokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_subscriber_tokens_SubscriberId",
                schema: "site",
                table: "subscriber_tokens",
                column: "SubscriberId");

            migrationBuilder.CreateIndex(
                name: "IX_subscriber_tokens_TokenHash",
                schema: "site",
                table: "subscriber_tokens",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateTable(
                name: "campaigns",
                schema: "site",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Site = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SentByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    RecipientCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaigns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "campaign_recipients",
                schema: "site",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CampaignId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubscriberId = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    QueuedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_campaign_recipients", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_campaigns_Site_CreatedAt",
                schema: "site",
                table: "campaigns",
                columns: new[] { "Site", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_campaign_recipients_CampaignId_QueuedAt",
                schema: "site",
                table: "campaign_recipients",
                columns: new[] { "CampaignId", "QueuedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_campaign_recipients_CampaignId_SubscriberId",
                schema: "site",
                table: "campaign_recipients",
                columns: new[] { "CampaignId", "SubscriberId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_campaign_recipients_MessageId",
                schema: "site",
                table: "campaign_recipients",
                column: "MessageId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "campaign_recipients", schema: "site");
            migrationBuilder.DropTable(name: "campaigns", schema: "site");

            migrationBuilder.DropIndex(
                name: "IX_subscribers_ConfirmationTokenHash",
                schema: "site",
                table: "subscribers");

            // A digest cannot be turned back into its link: going back gives every address a new token (old links stop working).
            migrationBuilder.AddColumn<string>(
                name: "Token",
                schema: "site",
                table: "subscribers",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql("""UPDATE site.subscribers SET "Token" = encode(sha256(convert_to("Id"::text || clock_timestamp()::text, 'UTF8')), 'hex');""");

            migrationBuilder.CreateIndex(
                name: "IX_subscribers_Token",
                schema: "site",
                table: "subscribers",
                column: "Token",
                unique: true);

            migrationBuilder.DropTable(name: "subscriber_tokens", schema: "site");

            migrationBuilder.DropColumn(name: "Reply", schema: "site", table: "contact_messages");
            migrationBuilder.DropColumn(name: "RepliedAt", schema: "site", table: "contact_messages");
            migrationBuilder.DropColumn(name: "RepliedByUserId", schema: "site", table: "contact_messages");
            migrationBuilder.DropColumn(name: "ConfirmationExpiresAt", schema: "site", table: "subscribers");
            migrationBuilder.DropColumn(name: "ConfirmationSentAt", schema: "site", table: "subscribers");
            migrationBuilder.DropColumn(name: "ConfirmationTokenHash", schema: "site", table: "subscribers");
            migrationBuilder.DropColumn(name: "ConsentVersion", schema: "site", table: "subscribers");
            migrationBuilder.DropColumn(name: "ConsentedAt", schema: "site", table: "subscribers");
            migrationBuilder.DropColumn(name: "PrivacyVersion", schema: "site", table: "subscribers");
        }
    }
}
