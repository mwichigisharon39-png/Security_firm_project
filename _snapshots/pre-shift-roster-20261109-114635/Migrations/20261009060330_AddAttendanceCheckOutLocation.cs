using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddAttendanceCheckOutLocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "CheckOutLatitude",
                table: "Attendance",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "CheckOutLongitude",
                table: "Attendance",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CheckOutPhotoPath",
                table: "Attendance",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CheckOutWithinGeofence",
                table: "Attendance",
                type: "bit",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CheckOutLatitude",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "CheckOutLongitude",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "CheckOutPhotoPath",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "CheckOutWithinGeofence",
                table: "Attendance");
        }
    }
}
