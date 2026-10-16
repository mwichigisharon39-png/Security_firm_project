using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddSupervisorUserIdToSite : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SupervisorUserId",
                table: "Site",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Site_SupervisorUserId",
                table: "Site",
                column: "SupervisorUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Site_Users_SupervisorUserId",
                table: "Site",
                column: "SupervisorUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Site_Users_SupervisorUserId",
                table: "Site");

            migrationBuilder.DropIndex(
                name: "IX_Site_SupervisorUserId",
                table: "Site");

            migrationBuilder.DropColumn(
                name: "SupervisorUserId",
                table: "Site");
        }
    }
}
