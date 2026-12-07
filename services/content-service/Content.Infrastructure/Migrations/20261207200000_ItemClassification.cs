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

            migrationBuilder.AddColumn<Guid[]>(
                name: "OutcomeIds",
                schema: "content",
                table: "items",
                type: "uuid[]",
                nullable: false,
                defaultValue: new Guid[0]);

            migrationBuilder.AddColumn<Guid>(
                name: "PrimaryOutcomeId",
                schema: "content",
                table: "items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UnitId",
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

            migrationBuilder.CreateIndex(
                name: "IX_items_OutcomeIds",
                schema: "content",
                table: "items",
                column: "OutcomeIds")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.CreateIndex(
                name: "IX_items_PrimaryOutcomeId",
                schema: "content",
                table: "items",
                column: "PrimaryOutcomeId");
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

            migrationBuilder.DropIndex(
                name: "IX_items_OutcomeIds",
                schema: "content",
                table: "items");

            migrationBuilder.DropIndex(
                name: "IX_items_PrimaryOutcomeId",
                schema: "content",
                table: "items");

            migrationBuilder.DropColumn(name: "Classification", schema: "content", table: "items");
            migrationBuilder.DropColumn(name: "Difficulty", schema: "content", table: "items");
            migrationBuilder.DropColumn(name: "Grade", schema: "content", table: "items");
            migrationBuilder.DropColumn(name: "LessonId", schema: "content", table: "items");
            migrationBuilder.DropColumn(name: "TopicId", schema: "content", table: "items");
            migrationBuilder.DropColumn(name: "UnitId", schema: "content", table: "items");
            migrationBuilder.DropColumn(name: "PrimaryOutcomeId", schema: "content", table: "items");
            migrationBuilder.DropColumn(name: "OutcomeIds", schema: "content", table: "items");
        }
    }
}
