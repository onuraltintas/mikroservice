using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Content.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ItemClassification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Classification",
                schema: "content",
                table: "items",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'::jsonb");

            migrationBuilder.AddColumn<int>(
                name: "Difficulty",
                schema: "content",
                table: "items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Grade",
                schema: "content",
                table: "items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LessonId",
                schema: "content",
                table: "items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TopicId",
                schema: "content",
                table: "items",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_items_Grade_Difficulty",
                schema: "content",
                table: "items",
                columns: new[] { "Grade", "Difficulty" });

            migrationBuilder.CreateIndex(
                name: "IX_items_LessonId_TopicId",
                schema: "content",
                table: "items",
                columns: new[] { "LessonId", "TopicId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_items_Grade_Difficulty",
                schema: "content",
                table: "items");

            migrationBuilder.DropIndex(
                name: "IX_items_LessonId_TopicId",
                schema: "content",
                table: "items");

            migrationBuilder.DropColumn(name: "Classification", schema: "content", table: "items");
            migrationBuilder.DropColumn(name: "Difficulty", schema: "content", table: "items");
            migrationBuilder.DropColumn(name: "Grade", schema: "content", table: "items");
            migrationBuilder.DropColumn(name: "LessonId", schema: "content", table: "items");
            migrationBuilder.DropColumn(name: "TopicId", schema: "content", table: "items");
        }
    }
}
