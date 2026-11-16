using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class RenameSupervisorVisitModel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Latitude",
                table: "Supervisorvisits");

            migrationBuilder.DropColumn(
                name: "Longitude",
                table: "Supervisorvisits");

            migrationBuilder.RenameColumn(
                name: "SupervisorUserId",
                table: "Supervisorvisits",
                newName: "SupervisorId");

            migrationBuilder.RenameColumn(
                name: "InspectionNotes",
                table: "Supervisorvisits",
                newName: "Remarks");

            migrationBuilder.RenameColumn(
                name: "GuardPresentAndUniformed",
                table: "Supervisorvisits",
                newName: "IsSiteSatisfactory");

            migrationBuilder.RenameColumn(
                name: "CheckInTime",
                table: "Supervisorvisits",
                newName: "VisitTime");

            migrationBuilder.AddColumn<int>(
                name: "GuardsOnDuty",
                table: "Supervisorvisits",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GuardsOnDuty",
                table: "Supervisorvisits");

            migrationBuilder.RenameColumn(
                name: "VisitTime",
                table: "Supervisorvisits",
                newName: "CheckInTime");

            migrationBuilder.RenameColumn(
                name: "SupervisorId",
                table: "Supervisorvisits",
                newName: "SupervisorUserId");

            migrationBuilder.RenameColumn(
                name: "Remarks",
                table: "Supervisorvisits",
                newName: "InspectionNotes");

            migrationBuilder.RenameColumn(
                name: "IsSiteSatisfactory",
                table: "Supervisorvisits",
                newName: "GuardPresentAndUniformed");

            migrationBuilder.AddColumn<double>(
                name: "Latitude",
                table: "Supervisorvisits",
                type: "float",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<double>(
                name: "Longitude",
                table: "Supervisorvisits",
                type: "float",
                nullable: false,
                defaultValue: 0.0);
        }
    }
}
