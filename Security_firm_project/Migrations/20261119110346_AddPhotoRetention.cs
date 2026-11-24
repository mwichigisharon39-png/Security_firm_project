using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddPhotoRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PhotoRetentionDays",
                table: "Properties",
                type: "int",
                nullable: false,
                defaultValue: 14);

            migrationBuilder.AddColumn<bool>(
                name: "PhotoRemoved",
                table: "DigitalOB",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ResolutionPhotoRemoved",
                table: "DigitalOB",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "PhotoRemoved",
                table: "Attendance",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PhotoRetentionDays",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "PhotoRemoved",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "ResolutionPhotoRemoved",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "PhotoRemoved",
                table: "Attendance");
        }
    }
}
