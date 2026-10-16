using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddReplacementCheckIn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ReliefAttendanceId",
                table: "EmergencyExitRequests",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReliefCheckedInAt",
                table: "EmergencyExitRequests",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReliefAttendanceId",
                table: "EmergencyExitRequests");

            migrationBuilder.DropColumn(
                name: "ReliefCheckedInAt",
                table: "EmergencyExitRequests");
        }
    }
}
