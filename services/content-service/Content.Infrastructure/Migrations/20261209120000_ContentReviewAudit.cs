using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Content.Infrastructure.Migrations
{
    /// <summary>
    /// ADR-002 F1 (09.12.2026): who last edited, sent and reviewed a version, and the reviewer's note. Kept on the version so
    /// the "an author cannot approve their own work" rule and the review history survive later drafts.
    /// </summary>
    public partial class ContentReviewAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(name: "LastEditedBy", schema: "content", table: "versions", type: "uuid", nullable: true);
            migrationBuilder.AddColumn<Guid>(name: "SubmittedBy", schema: "content", table: "versions", type: "uuid", nullable: true);
            migrationBuilder.AddColumn<DateTime>(name: "SubmittedAt", schema: "content", table: "versions", type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<Guid>(name: "ReviewedBy", schema: "content", table: "versions", type: "uuid", nullable: true);
            migrationBuilder.AddColumn<DateTime>(name: "ReviewedAt", schema: "content", table: "versions", type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<string>(name: "ReviewNote", schema: "content", table: "versions", type: "character varying(2000)",
                maxLength: 2000, nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var column in new[] { "ReviewNote", "ReviewedAt", "ReviewedBy", "SubmittedAt", "SubmittedBy", "LastEditedBy" })
                migrationBuilder.DropColumn(name: column, schema: "content", table: "versions");
        }
    }
}
