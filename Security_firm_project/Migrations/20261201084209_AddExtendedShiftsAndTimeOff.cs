using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddExtendedShiftsAndTimeOff : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "WeeklyOffDays",
                table: "Users",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WarningNote",
                table: "ShiftAssignments",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WarningText",
                table: "ShiftAssignments",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaxShiftHours",
                table: "Organizations",
                type: "int",
                nullable: false,
                defaultValue: 36);

            migrationBuilder.AddColumn<int>(
                name: "RestAfterLongShiftHours",
                table: "Organizations",
                type: "int",
                nullable: false,
                defaultValue: 12);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExtendedAt",
                table: "Attendance",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExtendedBy",
                table: "Attendance",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExtendedUntilUtc",
                table: "Attendance",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExtensionGuardReply",
                table: "Attendance",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExtensionGuardReplyAt",
                table: "Attendance",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExtensionNote",
                table: "Attendance",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExtensionReason",
                table: "Attendance",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExtraMinutes",
                table: "Attendance",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PlannedEndUtc",
                table: "Attendance",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "GuardTimeOffs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    GuardUserId = table.Column<int>(type: "int", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    StartDate = table.Column<DateTime>(type: "date", nullable: false),
                    EndDate = table.Column<DateTime>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CancelledBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    CancelledAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuardTimeOffs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GuardTimeOffs_Users_GuardUserId",
                        column: x => x.GuardUserId,
                        principalTable: "Users",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_GuardTimeOffs_GuardUserId_StartDate_EndDate",
                table: "GuardTimeOffs",
                columns: new[] { "GuardUserId", "StartDate", "EndDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GuardTimeOffs");

            migrationBuilder.DropColumn(
                name: "WeeklyOffDays",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "WarningNote",
                table: "ShiftAssignments");

            migrationBuilder.DropColumn(
                name: "WarningText",
                table: "ShiftAssignments");

            migrationBuilder.DropColumn(
                name: "MaxShiftHours",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "RestAfterLongShiftHours",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "ExtendedAt",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "ExtendedBy",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "ExtendedUntilUtc",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "ExtensionGuardReply",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "ExtensionGuardReplyAt",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "ExtensionNote",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "ExtensionReason",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "ExtraMinutes",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "PlannedEndUtc",
                table: "Attendance");
        }
    }
}
