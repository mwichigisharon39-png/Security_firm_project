using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddOBIncidentComplaintWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AssignedAdmin",
                table: "DigitalOB",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AssignedSupervisor",
                table: "DigitalOB",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EntryType",
                table: "DigitalOB",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ResolutionNotes",
                table: "DigitalOB",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ResolvedAt",
                table: "DigitalOB",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "DigitalOB",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AssignedAdmin",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "AssignedSupervisor",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "EntryType",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "ResolutionNotes",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "ResolvedAt",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "DigitalOB");
        }
    }
}
