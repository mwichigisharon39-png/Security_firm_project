using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <summary>
    /// Property portal (/p/{slug}): per-property slug, logo, brand colour and an on/off switch.
    /// Schema only: no rows are inserted or changed. Every existing property starts with the portal off.
    /// </summary>
    public partial class AddPropertyPortal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BrandColor",
                table: "Properties",
                type: "nvarchar(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsLoginEnabled",
                table: "Properties",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "LogoPath",
                table: "Properties",
                type: "nvarchar(260)",
                maxLength: 260,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Slug",
                table: "Properties",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Properties_Slug",
                table: "Properties",
                column: "Slug",
                unique: true,
                filter: "[Slug] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Properties_Slug",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "BrandColor",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "IsLoginEnabled",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "LogoPath",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "Slug",
                table: "Properties");
        }
    }
}
