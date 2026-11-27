using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <summary>
    /// NAN-37: company setting "Use property admins" (default on, so every existing company keeps its property admins).
    /// Independent of 20261125134614_AddUserSecondaryPhone (nan28): it only adds this one column.
    /// </summary>
    public partial class AddOrganizationUsePropertyAdmins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "UsePropertyAdmins",
                table: "Organizations",
                type: "bit",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UsePropertyAdmins",
                table: "Organizations");
        }
    }
}
