using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class V1GuardianMessaging : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CourseConversations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    GuardianContactId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeacherUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastMessageAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StaffReadAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    GuardianReadAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    MessageCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseConversations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CourseConversations_GuardianContacts_GuardianContactId",
                        column: x => x.GuardianContactId,
                        principalTable: "GuardianContacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CourseConversations_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CourseConversations_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CourseConversationAccesses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ViewerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    AccessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseConversationAccesses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CourseConversationAccesses_CourseConversations_Conversation~",
                        column: x => x.ConversationId,
                        principalTable: "CourseConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CourseMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Side = table.Column<int>(type: "integer", nullable: false),
                    SenderUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CourseMessages_CourseConversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "CourseConversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CourseConversationAccesses_ConversationId_AccessedAt",
                table: "CourseConversationAccesses",
                columns: new[] { "ConversationId", "AccessedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CourseConversationAccesses_ViewerUserId",
                table: "CourseConversationAccesses",
                column: "ViewerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CourseConversationAccesses_WorkspaceId",
                table: "CourseConversationAccesses",
                column: "WorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_CourseConversations_GuardianContactId",
                table: "CourseConversations",
                column: "GuardianContactId");

            migrationBuilder.CreateIndex(
                name: "IX_CourseConversations_Kind_StudentId_GuardianContactId",
                table: "CourseConversations",
                columns: new[] { "Kind", "StudentId", "GuardianContactId" },
                unique: true,
                filter: "\"TeacherUserId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CourseConversations_Kind_StudentId_GuardianContactId_Teache~",
                table: "CourseConversations",
                columns: new[] { "Kind", "StudentId", "GuardianContactId", "TeacherUserId" },
                unique: true,
                filter: "\"TeacherUserId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CourseConversations_StudentId",
                table: "CourseConversations",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_CourseConversations_TeacherUserId_LastMessageAt",
                table: "CourseConversations",
                columns: new[] { "TeacherUserId", "LastMessageAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CourseConversations_WorkspaceId_LastMessageAt",
                table: "CourseConversations",
                columns: new[] { "WorkspaceId", "LastMessageAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CourseMessages_ConversationId_SentAt",
                table: "CourseMessages",
                columns: new[] { "ConversationId", "SentAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CourseMessages_SenderUserId",
                table: "CourseMessages",
                column: "SenderUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CourseMessages_WorkspaceId",
                table: "CourseMessages",
                column: "WorkspaceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CourseConversationAccesses");

            migrationBuilder.DropTable(
                name: "CourseMessages");

            migrationBuilder.DropTable(
                name: "CourseConversations");
        }
    }
}
