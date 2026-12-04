using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddGuardPhotosAndIdentityChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProfilePhotoPath",
                table: "Users",
                type: "nvarchar(260)",
                maxLength: 260,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ProfilePhotoUpdatedAt",
                table: "Users",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProfilePhotoUpdatedBy",
                table: "Users",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ClientPhotoHistoryDays",
                table: "Organizations",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "IdentityCheckIncidentId",
                table: "Attendance",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IdentityCheckStatus",
                table: "Attendance",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Attendance_IdentityCheckIncidentId",
                table: "Attendance",
                column: "IdentityCheckIncidentId");

            migrationBuilder.AddForeignKey(
                name: "FK_Attendance_DigitalOB_IdentityCheckIncidentId",
                table: "Attendance",
                column: "IdentityCheckIncidentId",
                principalTable: "DigitalOB",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Attendance_DigitalOB_IdentityCheckIncidentId",
                table: "Attendance");

            migrationBuilder.DropIndex(
                name: "IX_Attendance_IdentityCheckIncidentId",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "ProfilePhotoPath",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ProfilePhotoUpdatedAt",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ProfilePhotoUpdatedBy",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ClientPhotoHistoryDays",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "IdentityCheckIncidentId",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "IdentityCheckStatus",
                table: "Attendance");
        }
    }
}
