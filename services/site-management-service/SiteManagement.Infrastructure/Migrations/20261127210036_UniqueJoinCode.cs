using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SiteManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UniqueJoinCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Properties_JoinCode",
                table: "Properties");

            migrationBuilder.CreateIndex(
                name: "IX_Properties_JoinCode",
                table: "Properties",
                column: "JoinCode",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Properties_JoinCode",
                table: "Properties");

            migrationBuilder.CreateIndex(
                name: "IX_Properties_JoinCode",
                table: "Properties",
                column: "JoinCode");
        }
    }
}
