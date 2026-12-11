using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OzelDers.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTeacherAvailabilityAndSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AvailabilityExceptions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TeacherId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    StudentId = table.Column<int>(type: "int", nullable: true),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    IsAvailable = table.Column<bool>(type: "bit", nullable: false),
                    StartLocalTime = table.Column<TimeOnly>(type: "time", nullable: true),
                    EndLocalTime = table.Column<TimeOnly>(type: "time", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AvailabilityExceptions", x => x.Id);
                    table.CheckConstraint("CK_AvailabilityExceptions_TimeRange", "([StartLocalTime] IS NULL AND [EndLocalTime] IS NULL) OR ([StartLocalTime] IS NOT NULL AND [EndLocalTime] IS NOT NULL AND [EndLocalTime] > [StartLocalTime])");
                    table.ForeignKey(
                        name: "FK_AvailabilityExceptions_AspNetUsers_TeacherId",
                        column: x => x.TeacherId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AvailabilityExceptions_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TeacherAvailabilities",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TeacherId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    DayOfWeek = table.Column<int>(type: "int", nullable: false),
                    StartLocalTime = table.Column<TimeOnly>(type: "time", nullable: false),
                    EndLocalTime = table.Column<TimeOnly>(type: "time", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherAvailabilities", x => x.Id);
                    table.CheckConstraint("CK_TeacherAvailabilities_TimeRange", "[EndLocalTime] > [StartLocalTime]");
                    table.ForeignKey(
                        name: "FK_TeacherAvailabilities_AspNetUsers_TeacherId",
                        column: x => x.TeacherId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TeacherSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TeacherId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    DefaultDurationMinutes = table.Column<int>(type: "int", nullable: false),
                    MinimumBreakMinutes = table.Column<int>(type: "int", nullable: false),
                    MaxDailyTeachingMinutes = table.Column<int>(type: "int", nullable: false),
                    NotificationsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherSettings", x => x.Id);
                    table.CheckConstraint("CK_TeacherSettings_DefaultDurationMinutes", "[DefaultDurationMinutes] >= 15 AND [DefaultDurationMinutes] <= 240");
                    table.CheckConstraint("CK_TeacherSettings_MaxDailyTeachingMinutes", "[MaxDailyTeachingMinutes] >= 30 AND [MaxDailyTeachingMinutes] <= 720");
                    table.CheckConstraint("CK_TeacherSettings_MinimumBreakMinutes", "[MinimumBreakMinutes] >= 0 AND [MinimumBreakMinutes] <= 120");
                    table.ForeignKey(
                        name: "FK_TeacherSettings_AspNetUsers_TeacherId",
                        column: x => x.TeacherId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AvailabilityExceptions_StudentId",
                table: "AvailabilityExceptions",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_AvailabilityExceptions_Teacher_Student_Date",
                table: "AvailabilityExceptions",
                columns: new[] { "TeacherId", "StudentId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherAvailabilities_Teacher_Day_Start",
                table: "TeacherAvailabilities",
                columns: new[] { "TeacherId", "DayOfWeek", "StartLocalTime" });

            migrationBuilder.CreateIndex(
                name: "UX_TeacherSettings_TeacherId",
                table: "TeacherSettings",
                column: "TeacherId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AvailabilityExceptions");

            migrationBuilder.DropTable(
                name: "TeacherAvailabilities");

            migrationBuilder.DropTable(
                name: "TeacherSettings");
        }
    }
}
