using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Learning.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ClassesAndAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AssignmentId",
                schema: "learning",
                table: "test_sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "classes",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerProduct = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Code = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ArchivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_classes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "assignments",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Instructions = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    AvailableFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DueAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AllowLate = table.Column<bool>(type: "boolean", nullable: false),
                    AllMembers = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_assignments_classes_ClassId",
                        column: x => x.ClassId,
                        principalSchema: "learning",
                        principalTable: "classes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "class_members",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ClassId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    JoinedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_class_members", x => x.Id);
                    table.ForeignKey(
                        name: "FK_class_members_classes_ClassId",
                        column: x => x.ClassId,
                        principalSchema: "learning",
                        principalTable: "classes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "assignment_items",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    PackageItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    TopicId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNo = table.Column<int>(type: "integer", nullable: false),
                    ContentType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Role = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assignment_items", x => x.Id);
                    table.ForeignKey(
                        name: "FK_assignment_items_assignments_AssignmentId",
                        column: x => x.AssignmentId,
                        principalSchema: "learning",
                        principalTable: "assignments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "assignment_recipients",
                schema: "learning",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    AssignedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SubmittedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Late = table.Column<bool>(type: "boolean", nullable: false),
                    Score = table.Column<double>(type: "double precision", nullable: true),
                    Max = table.Column<double>(type: "double precision", nullable: true),
                    NeedsGrading = table.Column<bool>(type: "boolean", nullable: false),
                    TeacherNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    GradedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assignment_recipients", x => x.Id);
                    table.ForeignKey(
                        name: "FK_assignment_recipients_assignments_AssignmentId",
                        column: x => x.AssignmentId,
                        principalSchema: "learning",
                        principalTable: "assignments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_test_sessions_AssignmentId_StudentId",
                schema: "learning",
                table: "test_sessions",
                columns: new[] { "AssignmentId", "StudentId" });

            migrationBuilder.CreateIndex(
                name: "IX_assignment_items_AssignmentId_PackageItemId",
                schema: "learning",
                table: "assignment_items",
                columns: new[] { "AssignmentId", "PackageItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_assignment_items_PackageItemId",
                schema: "learning",
                table: "assignment_items",
                column: "PackageItemId");

            migrationBuilder.CreateIndex(
                name: "IX_assignment_recipients_AssignmentId_StudentId",
                schema: "learning",
                table: "assignment_recipients",
                columns: new[] { "AssignmentId", "StudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_assignment_recipients_StudentId",
                schema: "learning",
                table: "assignment_recipients",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_assignments_ClassId_Status",
                schema: "learning",
                table: "assignments",
                columns: new[] { "ClassId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_assignments_OwnerId",
                schema: "learning",
                table: "assignments",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_class_members_ClassId_StudentId",
                schema: "learning",
                table: "class_members",
                columns: new[] { "ClassId", "StudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_class_members_StudentId",
                schema: "learning",
                table: "class_members",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_classes_Code",
                schema: "learning",
                table: "classes",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_classes_OwnerId",
                schema: "learning",
                table: "classes",
                column: "OwnerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "assignment_items",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "assignment_recipients",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "class_members",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "assignments",
                schema: "learning");

            migrationBuilder.DropTable(
                name: "classes",
                schema: "learning");

            migrationBuilder.DropIndex(
                name: "IX_test_sessions_AssignmentId_StudentId",
                schema: "learning",
                table: "test_sessions");

            migrationBuilder.DropColumn(
                name: "AssignmentId",
                schema: "learning",
                table: "test_sessions");
        }
    }
}
