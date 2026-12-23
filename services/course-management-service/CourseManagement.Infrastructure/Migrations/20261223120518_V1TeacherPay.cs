using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class V1TeacherPay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "TeachersSeePay",
                table: "Workspaces",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PayMonth",
                table: "Expenses",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TeacherUserId",
                table: "Expenses",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PaymentTeacherShares",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeacherUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentTeacherShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PaymentTeacherShares_Payments_PaymentId",
                        column: x => x.PaymentId,
                        principalTable: "Payments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentTeacherShares_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TeacherPayRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeacherUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Rate = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherPayRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeacherPayRules_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_WorkspaceId_PayMonth",
                table: "Expenses",
                columns: new[] { "WorkspaceId", "PayMonth" },
                filter: "\"PayMonth\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTeacherShares_PaymentId_TeacherUserId",
                table: "PaymentTeacherShares",
                columns: new[] { "PaymentId", "TeacherUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTeacherShares_WorkspaceId",
                table: "PaymentTeacherShares",
                column: "WorkspaceId");

            migrationBuilder.CreateIndex(
                name: "IX_TeacherPayRules_WorkspaceId_TeacherUserId_StartsOn",
                table: "TeacherPayRules",
                columns: new[] { "WorkspaceId", "TeacherUserId", "StartsOn" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PaymentTeacherShares");

            migrationBuilder.DropTable(
                name: "TeacherPayRules");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_WorkspaceId_PayMonth",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "TeachersSeePay",
                table: "Workspaces");

            migrationBuilder.DropColumn(
                name: "PayMonth",
                table: "Expenses");

            migrationBuilder.DropColumn(
                name: "TeacherUserId",
                table: "Expenses");
        }
    }
}
