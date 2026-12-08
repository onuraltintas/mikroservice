using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Curriculum.Infrastructure.Migrations
{
    /// <summary>
    /// ADR-003, step 4d (07.12.2026): curriculum.record_change_set(summary, published_by, upserts, deletes), the change-set
    /// recorder for content packs that edit the curriculum database with SQL. The model does not change.
    /// </summary>
    public partial class ChangeSetFunction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(CurriculumChangeFunctionSql.Create);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(CurriculumChangeFunctionSql.Drop);
        }
    }
}
