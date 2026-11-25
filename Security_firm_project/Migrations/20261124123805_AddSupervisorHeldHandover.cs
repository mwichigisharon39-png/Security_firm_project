using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddSupervisorHeldHandover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "HandoverType",
                table: "ShiftHandovers",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "GuardToGuard");

            migrationBuilder.AddColumn<DateTime>(
                name: "HeldAt",
                table: "ShiftHandovers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HeldBy",
                table: "ShiftHandovers",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SentToSupervisorAt",
                table: "ShiftHandovers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubstituteAssignedAt",
                table: "ShiftHandovers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubstituteAssignedBy",
                table: "ShiftHandovers",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubstituteGuardId",
                table: "ShiftHandovers",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SubstituteGuardUserId",
                table: "ShiftHandovers",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LeaveMode",
                table: "Properties",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Permission");

            migrationBuilder.AddColumn<int>(
                name: "UncoveredAlertMinutes",
                table: "Properties",
                type: "int",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.CreateIndex(
                name: "IX_ShiftHandovers_SubstituteGuardUserId_Status",
                table: "ShiftHandovers",
                columns: new[] { "SubstituteGuardUserId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ShiftHandovers_SubstituteGuardUserId_Status",
                table: "ShiftHandovers");

            migrationBuilder.DropColumn(
                name: "HandoverType",
                table: "ShiftHandovers");

            migrationBuilder.DropColumn(
                name: "HeldAt",
                table: "ShiftHandovers");

            migrationBuilder.DropColumn(
                name: "HeldBy",
                table: "ShiftHandovers");

            migrationBuilder.DropColumn(
                name: "SentToSupervisorAt",
                table: "ShiftHandovers");

            migrationBuilder.DropColumn(
                name: "SubstituteAssignedAt",
                table: "ShiftHandovers");

            migrationBuilder.DropColumn(
                name: "SubstituteAssignedBy",
                table: "ShiftHandovers");

            migrationBuilder.DropColumn(
                name: "SubstituteGuardId",
                table: "ShiftHandovers");

            migrationBuilder.DropColumn(
                name: "SubstituteGuardUserId",
                table: "ShiftHandovers");

            migrationBuilder.DropColumn(
                name: "LeaveMode",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "UncoveredAlertMinutes",
                table: "Properties");
        }
    }
}
