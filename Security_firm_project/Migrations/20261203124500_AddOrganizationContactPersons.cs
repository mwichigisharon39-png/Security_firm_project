using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <summary>
    /// Named contact persons for the security company, shown to the client on the Contact page.
    /// Operations admin sets a main person (name, phone, email) and an optional second person on Settings.
    /// </summary>
    public partial class AddOrganizationContactPersons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ContactPersonEmail",
                table: "Organizations",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContactPersonName",
                table: "Organizations",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContactPersonPhone",
                table: "Organizations",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SecondaryContactPersonEmail",
                table: "Organizations",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SecondaryContactPersonName",
                table: "Organizations",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SecondaryContactPersonPhone",
                table: "Organizations",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ContactPersonEmail",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "ContactPersonName",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "ContactPersonPhone",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "SecondaryContactPersonEmail",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "SecondaryContactPersonName",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "SecondaryContactPersonPhone",
                table: "Organizations");
        }
    }
}
