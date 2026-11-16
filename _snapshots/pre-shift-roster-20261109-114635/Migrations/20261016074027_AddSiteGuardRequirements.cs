using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddSiteGuardRequirements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DayGuardsRequired",
                table: "Site",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "NightGuardsRequired",
                table: "Site",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "DayGuardsRequired",
                table: "ClientInvitations",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "NightGuardsRequired",
                table: "ClientInvitations",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "GuardRequirementRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClientUserId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ClientUserPk = table.Column<int>(type: "int", nullable: false),
                    OrganizationId = table.Column<int>(type: "int", nullable: true),
                    SiteId = table.Column<int>(type: "int", nullable: true),
                    DayGuards = table.Column<int>(type: "int", nullable: false),
                    NightGuards = table.Column<int>(type: "int", nullable: false),
                    PreviousDayGuards = table.Column<int>(type: "int", nullable: true),
                    PreviousNightGuards = table.Column<int>(type: "int", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Source = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReviewedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuardRequirementRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GuardRequirementRequests_Site_SiteId",
                        column: x => x.SiteId,
                        principalTable: "Site",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_GuardRequirementRequests_OrganizationId_Status_CreatedAt",
                table: "GuardRequirementRequests",
                columns: new[] { "OrganizationId", "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_GuardRequirementRequests_SiteId",
                table: "GuardRequirementRequests",
                column: "SiteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GuardRequirementRequests");

            migrationBuilder.DropColumn(
                name: "DayGuardsRequired",
                table: "Site");

            migrationBuilder.DropColumn(
                name: "NightGuardsRequired",
                table: "Site");

            migrationBuilder.DropColumn(
                name: "DayGuardsRequired",
                table: "ClientInvitations");

            migrationBuilder.DropColumn(
                name: "NightGuardsRequired",
                table: "ClientInvitations");
        }
    }
}
