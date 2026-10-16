using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddGeofenceToAttendance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ClockOutTime",
                table: "Attendance");

            migrationBuilder.RenameColumn(
                name: "IsGpsVerified",
                table: "Attendance",
                newName: "IsWithinGeofence");

            migrationBuilder.RenameColumn(
                name: "GuardUserId",
                table: "Attendance",
                newName: "GuardId");

            migrationBuilder.RenameColumn(
                name: "ClockInTime",
                table: "Attendance",
                newName: "Timestamp");

            migrationBuilder.RenameColumn(
                name: "ClockInLongitude",
                table: "Attendance",
                newName: "Longitude");

            migrationBuilder.RenameColumn(
                name: "ClockInLatitude",
                table: "Attendance",
                newName: "Latitude");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Timestamp",
                table: "Attendance",
                newName: "ClockInTime");

            migrationBuilder.RenameColumn(
                name: "Longitude",
                table: "Attendance",
                newName: "ClockInLongitude");

            migrationBuilder.RenameColumn(
                name: "Latitude",
                table: "Attendance",
                newName: "ClockInLatitude");

            migrationBuilder.RenameColumn(
                name: "IsWithinGeofence",
                table: "Attendance",
                newName: "IsGpsVerified");

            migrationBuilder.RenameColumn(
                name: "GuardId",
                table: "Attendance",
                newName: "GuardUserId");

            migrationBuilder.AddColumn<DateTime>(
                name: "ClockOutTime",
                table: "Attendance",
                type: "datetime2",
                nullable: true);
        }
    }
}
