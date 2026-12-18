using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class V1GuardianAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AccountLinkedAt",
                table: "GuardianContacts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UserId",
                table: "GuardianContacts",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CourseGuardianInvitations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    GuardianContactId = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    CodeHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    AcceptedUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseGuardianInvitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CourseGuardianInvitations_GuardianContacts_GuardianContactId",
                        column: x => x.GuardianContactId,
                        principalTable: "GuardianContacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CourseGuardianInvitations_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GuardianContacts_UserId",
                table: "GuardianContacts",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_GuardianContacts_WorkspaceId_UserId",
                table: "GuardianContacts",
                columns: new[] { "WorkspaceId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_CourseGuardianInvitations_CodeHash",
                table: "CourseGuardianInvitations",
                column: "CodeHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CourseGuardianInvitations_GuardianContactId",
                table: "CourseGuardianInvitations",
                column: "GuardianContactId",
                unique: true,
                filter: "\"Status\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_CourseGuardianInvitations_WorkspaceId_CreatedAt",
                table: "CourseGuardianInvitations",
                columns: new[] { "WorkspaceId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CourseGuardianInvitations");

            migrationBuilder.DropIndex(
                name: "IX_GuardianContacts_UserId",
                table: "GuardianContacts");

            migrationBuilder.DropIndex(
                name: "IX_GuardianContacts_WorkspaceId_UserId",
                table: "GuardianContacts");

            migrationBuilder.DropColumn(
                name: "AccountLinkedAt",
                table: "GuardianContacts");

            migrationBuilder.DropColumn(
                name: "UserId",
                table: "GuardianContacts");
        }
    }
}
