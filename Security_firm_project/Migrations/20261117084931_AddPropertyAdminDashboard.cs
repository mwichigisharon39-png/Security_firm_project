using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddPropertyAdminDashboard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ChecklistJson",
                table: "Supervisorvisits",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GuardOnPost",
                table: "Supervisorvisits",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InspectorRole",
                table: "Supervisorvisits",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PropertyId",
                table: "ShiftDefinitions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AssignedGuardUserId",
                table: "PatrolRoutes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DaysOfWeek",
                table: "PatrolRoutes",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "EndDate",
                table: "PatrolRoutes",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ShiftDefinitionId",
                table: "PatrolRoutes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "StartDate",
                table: "PatrolRoutes",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SiteInspectionItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    PropertyId = table.Column<int>(type: "int", nullable: false),
                    SiteId = table.Column<int>(type: "int", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteInspectionItems", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShiftDefinitions_OrganizationId_PropertyId",
                table: "ShiftDefinitions",
                columns: new[] { "OrganizationId", "PropertyId" });

            migrationBuilder.CreateIndex(
                name: "IX_SiteInspectionItems_OrganizationId_PropertyId_SiteId_SortOrder",
                table: "SiteInspectionItems",
                columns: new[] { "OrganizationId", "PropertyId", "SiteId", "SortOrder" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SiteInspectionItems");

            migrationBuilder.DropIndex(
                name: "IX_ShiftDefinitions_OrganizationId_PropertyId",
                table: "ShiftDefinitions");

            migrationBuilder.DropColumn(
                name: "ChecklistJson",
                table: "Supervisorvisits");

            migrationBuilder.DropColumn(
                name: "GuardOnPost",
                table: "Supervisorvisits");

            migrationBuilder.DropColumn(
                name: "InspectorRole",
                table: "Supervisorvisits");

            migrationBuilder.DropColumn(
                name: "PropertyId",
                table: "ShiftDefinitions");

            migrationBuilder.DropColumn(
                name: "AssignedGuardUserId",
                table: "PatrolRoutes");

            migrationBuilder.DropColumn(
                name: "DaysOfWeek",
                table: "PatrolRoutes");

            migrationBuilder.DropColumn(
                name: "EndDate",
                table: "PatrolRoutes");

            migrationBuilder.DropColumn(
                name: "ShiftDefinitionId",
                table: "PatrolRoutes");

            migrationBuilder.DropColumn(
                name: "StartDate",
                table: "PatrolRoutes");
        }
    }
}
