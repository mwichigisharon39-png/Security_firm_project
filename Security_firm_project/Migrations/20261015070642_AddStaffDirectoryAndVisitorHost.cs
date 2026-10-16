using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddStaffDirectoryAndVisitorHost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "HostNotifiedAt",
                table: "Visitors",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HostNotifiedBy",
                table: "Visitors",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HostOffice",
                table: "Visitors",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HostPosition",
                table: "Visitors",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HostStaffId",
                table: "Visitors",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StaffMembers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: true),
                    SiteId = table.Column<int>(type: "int", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Position = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    OfficeLocation = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffMembers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StaffMembers_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_StaffMembers_Site_SiteId",
                        column: x => x.SiteId,
                        principalTable: "Site",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Visitors_HostStaffId",
                table: "Visitors",
                column: "HostStaffId");

            migrationBuilder.CreateIndex(
                name: "IX_StaffMembers_OrganizationId_IsActive_Name",
                table: "StaffMembers",
                columns: new[] { "OrganizationId", "IsActive", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_StaffMembers_SiteId",
                table: "StaffMembers",
                column: "SiteId");

            migrationBuilder.AddForeignKey(
                name: "FK_Visitors_StaffMembers_HostStaffId",
                table: "Visitors",
                column: "HostStaffId",
                principalTable: "StaffMembers",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Visitors_StaffMembers_HostStaffId",
                table: "Visitors");

            migrationBuilder.DropTable(
                name: "StaffMembers");

            migrationBuilder.DropIndex(
                name: "IX_Visitors_HostStaffId",
                table: "Visitors");

            migrationBuilder.DropColumn(
                name: "HostNotifiedAt",
                table: "Visitors");

            migrationBuilder.DropColumn(
                name: "HostNotifiedBy",
                table: "Visitors");

            migrationBuilder.DropColumn(
                name: "HostOffice",
                table: "Visitors");

            migrationBuilder.DropColumn(
                name: "HostPosition",
                table: "Visitors");

            migrationBuilder.DropColumn(
                name: "HostStaffId",
                table: "Visitors");
        }
    }
}
