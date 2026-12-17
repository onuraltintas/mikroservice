using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coaching.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class InstitutionParentMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_coaching_conversation_kind",
                schema: "coaching",
                table: "coaching_conversations");

            migrationBuilder.CreateTable(
                name: "coaching_announcements",
                schema: "coaching",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InstitutionId = table.Column<Guid>(type: "uuid", nullable: false),
                    SentByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    SentAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RecipientCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<string>(type: "text", nullable: true),
                    UpdatedBy = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_coaching_announcements", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "coaching_announcement_recipients",
                schema: "coaching",
                columns: table => new
                {
                    AnnouncementId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReadAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_coaching_announcement_recipients", x => new { x.AnnouncementId, x.ParentUserId });
                    table.ForeignKey(
                        name: "FK_coaching_announcement_recipients_coaching_announcements_Ann~",
                        column: x => x.AnnouncementId,
                        principalSchema: "coaching",
                        principalTable: "coaching_announcements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_coaching_conversation_kind",
                schema: "coaching",
                table: "coaching_conversations",
                sql: "(\"Kind\" = 'TeacherStudent' AND \"CounterpartUserId\" = \"StudentUserId\") OR (\"Kind\" = 'TeacherParent' AND \"CounterpartUserId\" <> \"StudentUserId\") OR (\"Kind\" = 'InstitutionParent' AND \"CounterpartUserId\" <> \"StudentUserId\" AND \"InstitutionId\" IS NOT NULL AND \"InstitutionId\" = \"TeacherUserId\")");

            migrationBuilder.CreateIndex(
                name: "IX_coaching_announcement_recipients_ParentUserId",
                schema: "coaching",
                table: "coaching_announcement_recipients",
                column: "ParentUserId");

            migrationBuilder.CreateIndex(
                name: "IX_coaching_announcements_InstitutionId_SentAt",
                schema: "coaching",
                table: "coaching_announcements",
                columns: new[] { "InstitutionId", "SentAt" });

            migrationBuilder.CreateIndex(
                name: "IX_coaching_announcements_SentAt",
                schema: "coaching",
                table: "coaching_announcements",
                column: "SentAt");

            migrationBuilder.CreateIndex(
                name: "IX_coaching_announcements_SentByUserId",
                schema: "coaching",
                table: "coaching_announcements",
                column: "SentByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The older constraint does not know this kind: these conversations go first (their messages and files cascade).
            migrationBuilder.Sql("DELETE FROM coaching.coaching_conversations WHERE \"Kind\" = 'InstitutionParent';");
            migrationBuilder.DropTable(
                name: "coaching_announcement_recipients",
                schema: "coaching");

            migrationBuilder.DropTable(
                name: "coaching_announcements",
                schema: "coaching");

            migrationBuilder.DropCheckConstraint(
                name: "ck_coaching_conversation_kind",
                schema: "coaching",
                table: "coaching_conversations");

            migrationBuilder.AddCheckConstraint(
                name: "ck_coaching_conversation_kind",
                schema: "coaching",
                table: "coaching_conversations",
                sql: "(\"Kind\" = 'TeacherStudent' AND \"CounterpartUserId\" = \"StudentUserId\") OR (\"Kind\" = 'TeacherParent' AND \"CounterpartUserId\" <> \"StudentUserId\")");
        }
    }
}
