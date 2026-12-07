using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coaching.Infrastructure.Data.Migrations
{
    /// <summary>
    /// ADR-003 B3.2b (08.12.2026): the school and programme catalog belongs to the curriculum service, so a goal keeps its
    /// target's id without a foreign key to Koçluk's old copy (target_catalog). The indexes stay. Down puts the links back and
    /// fails if a goal points at a target the old copy does not have.
    /// </summary>
    public partial class GoalTargetsWithoutCatalogLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE coaching.academic_goals DROP CONSTRAINT IF EXISTS "FK_academic_goals_target_catalog_target_school_id";
                ALTER TABLE coaching.academic_goals DROP CONSTRAINT IF EXISTS "FK_academic_goals_target_catalog_target_university_program_id";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddForeignKey(
                name: "FK_academic_goals_target_catalog_target_school_id",
                schema: "coaching",
                table: "academic_goals",
                column: "target_school_id",
                principalSchema: "coaching",
                principalTable: "target_catalog",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_academic_goals_target_catalog_target_university_program_id",
                schema: "coaching",
                table: "academic_goals",
                column: "target_university_program_id",
                principalSchema: "coaching",
                principalTable: "target_catalog",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
