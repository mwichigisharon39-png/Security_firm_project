using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddIncidentGuardAssignment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AssignedGuardId",
                table: "DigitalOB",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EscalatedBy",
                table: "DigitalOB",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EscalatedToAdminAt",
                table: "DigitalOB",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EscalationNote",
                table: "DigitalOB",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "GuardAssignedAt",
                table: "DigitalOB",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GuardAssignedBy",
                table: "DigitalOB",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GuardResolutionNote",
                table: "DigitalOB",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "GuardResolvedAt",
                table: "DigitalOB",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GuardStatus",
                table: "DigitalOB",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AssignedGuardId",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "EscalatedBy",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "EscalatedToAdminAt",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "EscalationNote",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "GuardAssignedAt",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "GuardAssignedBy",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "GuardResolutionNote",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "GuardResolvedAt",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "GuardStatus",
                table: "DigitalOB");
        }
    }
}
