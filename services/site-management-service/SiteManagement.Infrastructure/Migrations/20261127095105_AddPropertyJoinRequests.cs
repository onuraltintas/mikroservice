using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SiteManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPropertyJoinRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "JoinCode",
                table: "Properties",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "PropertyJoinRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequesterIdentityUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    FullName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Email = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    PhoneNumber = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    RequestedRole = table.Column<int>(type: "integer", nullable: false),
                    BlockName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    UnitNumber = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: true),
                    Note = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ReviewedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RejectionReason = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PropertyJoinRequests", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Properties_JoinCode",
                table: "Properties",
                column: "JoinCode");

            migrationBuilder.CreateIndex(
                name: "IX_PropertyJoinRequests_PropertyId_Status",
                table: "PropertyJoinRequests",
                columns: new[] { "PropertyId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PropertyJoinRequests_RequesterIdentityUserId_Status",
                table: "PropertyJoinRequests",
                columns: new[] { "RequesterIdentityUserId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PropertyJoinRequests");

            migrationBuilder.DropIndex(
                name: "IX_Properties_JoinCode",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "JoinCode",
                table: "Properties");
        }
    }
}
