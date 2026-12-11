using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OzelDers.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddScheduleDraftTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ScheduleDrafts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TeacherId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    WeekStartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    VariantIndex = table.Column<int>(type: "int", nullable: false),
                    SlotStepMinutes = table.Column<int>(type: "int", nullable: false),
                    InputFingerprint = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    SoftScore = table.Column<int>(type: "int", nullable: false),
                    TotalIdleGapMinutes = table.Column<int>(type: "int", nullable: false),
                    SelectedStudentSubjectIdsCsv = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    MovableLessonIdsCsv = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    UnscheduledSummaryJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ApprovedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScheduleDrafts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ScheduleDrafts_AspNetUsers_TeacherId",
                        column: x => x.TeacherId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ScheduleDraftLessons",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DraftId = table.Column<int>(type: "int", nullable: false),
                    ExistingLessonId = table.Column<int>(type: "int", nullable: true),
                    StudentSubjectId = table.Column<int>(type: "int", nullable: false),
                    StartUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    OriginalStartUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    OriginalEndUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Action = table.Column<int>(type: "int", nullable: false),
                    ValidationStatus = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScheduleDraftLessons", x => x.Id);
                    table.CheckConstraint("CK_ScheduleDraftLessons_TimeRange", "[EndUtc] > [StartUtc]");
                    table.ForeignKey(
                        name: "FK_ScheduleDraftLessons_Lessons_ExistingLessonId",
                        column: x => x.ExistingLessonId,
                        principalTable: "Lessons",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ScheduleDraftLessons_ScheduleDrafts_DraftId",
                        column: x => x.DraftId,
                        principalTable: "ScheduleDrafts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ScheduleDraftLessons_StudentSubjects_StudentSubjectId",
                        column: x => x.StudentSubjectId,
                        principalTable: "StudentSubjects",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleDraftLessons_Draft_StartUtc",
                table: "ScheduleDraftLessons",
                columns: new[] { "DraftId", "StartUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleDraftLessons_ExistingLessonId",
                table: "ScheduleDraftLessons",
                column: "ExistingLessonId");

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleDraftLessons_StudentSubjectId",
                table: "ScheduleDraftLessons",
                column: "StudentSubjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleDrafts_Teacher_Week_Status",
                table: "ScheduleDrafts",
                columns: new[] { "TeacherId", "WeekStartDate", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ScheduleDraftLessons");

            migrationBuilder.DropTable(
                name: "ScheduleDrafts");
        }
    }
}
