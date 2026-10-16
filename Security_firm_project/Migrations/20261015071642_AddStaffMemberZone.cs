using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddStaffMemberZone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ZoneId",
                table: "StaffMembers",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_StaffMembers_ZoneId",
                table: "StaffMembers",
                column: "ZoneId");

            migrationBuilder.AddForeignKey(
                name: "FK_StaffMembers_Zones_ZoneId",
                table: "StaffMembers",
                column: "ZoneId",
                principalTable: "Zones",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_StaffMembers_Zones_ZoneId",
                table: "StaffMembers");

            migrationBuilder.DropIndex(
                name: "IX_StaffMembers_ZoneId",
                table: "StaffMembers");

            migrationBuilder.DropColumn(
                name: "ZoneId",
                table: "StaffMembers");
        }
    }
}
