using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Identity.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ParentLinkLearningVisible : Migration
    {
        // ADR-004 L2.4: existing links start with maxöğren visible, like the other products.
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "learning_visible",
                schema: "identity",
                table: "parent_student_relationships",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "learning_visible",
                schema: "identity",
                table: "parent_student_relationships");
        }
    }
}
