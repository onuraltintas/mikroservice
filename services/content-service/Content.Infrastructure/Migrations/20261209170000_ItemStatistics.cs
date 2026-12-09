using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Content.Infrastructure.Migrations
{
    /// <summary>ADR-002 F5 (09.12.2026): classical item statistics per published question version.</summary>
    public partial class ItemStatistics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "item_statistics",
                schema: "content",
                columns: table => new
                {
                    ContentItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNo = table.Column<int>(type: "integer", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    ScoreSum = table.Column<double>(type: "double precision", nullable: false),
                    MaxSum = table.Column<double>(type: "double precision", nullable: false),
                    CorrectCount = table.Column<int>(type: "integer", nullable: false),
                    ManualCount = table.Column<int>(type: "integer", nullable: false),
                    TimeMsSum = table.Column<long>(type: "bigint", nullable: false),
                    TimedCount = table.Column<int>(type: "integer", nullable: false),
                    ChoiceCounts = table.Column<string>(type: "jsonb", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_item_statistics", x => new { x.ContentItemId, x.VersionNo });
                    table.ForeignKey(
                        name: "FK_item_statistics_items_ContentItemId",
                        column: x => x.ContentItemId,
                        principalSchema: "content",
                        principalTable: "items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "item_statistics", schema: "content");
        }
    }
}
