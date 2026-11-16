using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddSlugAndSiteOrganizationRelationship : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "OrganizationId",
                table: "Site",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Slug",
                table: "Organizations",
                type: "nvarchar(450)",
                nullable: false,
                defaultValue: "");

            // Backfill existing ISACA organization
            migrationBuilder.Sql("UPDATE Organizations SET Slug = 'isaca' WHERE Name = 'ISACA' AND (Slug = '' OR Slug IS NULL);");

            // Seed the original Romulus Security organization
            migrationBuilder.Sql(@"
                IF NOT EXISTS (SELECT 1 FROM Organizations WHERE Name = 'Romulus Security' OR Slug = 'romulus-security')
                BEGIN
                    INSERT INTO Organizations (Name, BusinessRegistrationNumber, ContactEmail, Phone, IsActive, CreatedAt, Slug)
                    VALUES ('Romulus Security', 'ROM-001', 'admin@security.com', '+254 700 000 000', 1, GETUTCDATE(), 'romulus-security');
                END
            ");

            // Associate pre-existing sites with Romulus Security
            migrationBuilder.Sql(@"
                DECLARE @RomulusId INT;
                SELECT TOP 1 @RomulusId = Id FROM Organizations WHERE Slug = 'romulus-security';
                IF @RomulusId IS NOT NULL
                BEGIN
                    UPDATE Site SET OrganizationId = @RomulusId WHERE OrganizationId IS NULL;
                END
            ");

            migrationBuilder.CreateIndex(
                name: "IX_Site_OrganizationId",
                table: "Site",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Organizations_Slug",
                table: "Organizations",
                column: "Slug",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Site_Organizations_OrganizationId",
                table: "Site",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Site_Organizations_OrganizationId",
                table: "Site");

            migrationBuilder.DropIndex(
                name: "IX_Site_OrganizationId",
                table: "Site");

            migrationBuilder.DropIndex(
                name: "IX_Organizations_Slug",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "Site");

            migrationBuilder.DropColumn(
                name: "Slug",
                table: "Organizations");
        }
    }
}
