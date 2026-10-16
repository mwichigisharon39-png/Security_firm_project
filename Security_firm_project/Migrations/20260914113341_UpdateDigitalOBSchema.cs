using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class UpdateDigitalOBSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PhotoUrl",
                table: "DigitalOB");

            migrationBuilder.RenameColumn(
                name: "Details",
                table: "DigitalOB",
                newName: "Priority");

            migrationBuilder.RenameColumn(
                name: "Category",
                table: "DigitalOB",
                newName: "IncidentType");

            migrationBuilder.RenameColumn(
                name: "AuthorUserId",
                table: "DigitalOB",
                newName: "GuardId");

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "DigitalOB",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Description",
                table: "DigitalOB");

            migrationBuilder.RenameColumn(
                name: "Priority",
                table: "DigitalOB",
                newName: "Details");

            migrationBuilder.RenameColumn(
                name: "IncidentType",
                table: "DigitalOB",
                newName: "Category");

            migrationBuilder.RenameColumn(
                name: "GuardId",
                table: "DigitalOB",
                newName: "AuthorUserId");

            migrationBuilder.AddColumn<string>(
                name: "PhotoUrl",
                table: "DigitalOB",
                type: "nvarchar(max)",
                nullable: true);
        }
    }
}
