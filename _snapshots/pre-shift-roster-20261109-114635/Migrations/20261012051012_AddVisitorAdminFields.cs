using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddVisitorAdminFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Company",
                table: "Visitors",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HostName",
                table: "Visitors",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Phone",
                table: "Visitors",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhotoPath",
                table: "Visitors",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SignedOutBy",
                table: "Visitors",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VehicleReg",
                table: "Visitors",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Company",
                table: "Visitors");

            migrationBuilder.DropColumn(
                name: "HostName",
                table: "Visitors");

            migrationBuilder.DropColumn(
                name: "Phone",
                table: "Visitors");

            migrationBuilder.DropColumn(
                name: "PhotoPath",
                table: "Visitors");

            migrationBuilder.DropColumn(
                name: "SignedOutBy",
                table: "Visitors");

            migrationBuilder.DropColumn(
                name: "VehicleReg",
                table: "Visitors");
        }
    }
}
