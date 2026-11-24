using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Security_firm_project.Data;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <summary>Organisation and property columns so security and activity rows can be limited to one company or one property.</summary>
    [DbContext(typeof(Security_firm_projectContext))]
    [Migration("20261119130000_AddAuditLogScope")]
    public class AddAuditLogScope : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "AuditLogs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PropertyId",
                table: "AuditLogs",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_OrganizationId_Timestamp",
                table: "AuditLogs",
                columns: new[] { "OrganizationId", "Timestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_PropertyId_Timestamp",
                table: "AuditLogs",
                columns: new[] { "PropertyId", "Timestamp" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AuditLogs_PropertyId_Timestamp",
                table: "AuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_AuditLogs_OrganizationId_Timestamp",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "PropertyId",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "AuditLogs");
        }
    }
}
