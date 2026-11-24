using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddPropertyRegionZone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RegionId",
                table: "Properties",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ZoneId",
                table: "Properties",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Properties_RegionId",
                table: "Properties",
                column: "RegionId");

            migrationBuilder.CreateIndex(
                name: "IX_Properties_ZoneId",
                table: "Properties",
                column: "ZoneId");

            migrationBuilder.AddForeignKey(
                name: "FK_Properties_Regions_RegionId",
                table: "Properties",
                column: "RegionId",
                principalTable: "Regions",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Properties_Zones_ZoneId",
                table: "Properties",
                column: "ZoneId",
                principalTable: "Zones",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Properties_Regions_RegionId",
                table: "Properties");

            migrationBuilder.DropForeignKey(
                name: "FK_Properties_Zones_ZoneId",
                table: "Properties");

            migrationBuilder.DropIndex(
                name: "IX_Properties_RegionId",
                table: "Properties");

            migrationBuilder.DropIndex(
                name: "IX_Properties_ZoneId",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "RegionId",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "ZoneId",
                table: "Properties");
        }
    }
}
