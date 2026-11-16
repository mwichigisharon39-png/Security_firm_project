using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddPropertySubTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PropertySubTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    PropertyTypeId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PropertySubTypes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PropertySubTypes_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PropertySubTypes_PropertyTypes_PropertyTypeId",
                        column: x => x.PropertyTypeId,
                        principalTable: "PropertyTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PropertySubTypes_OrganizationId_PropertyTypeId_Name",
                table: "PropertySubTypes",
                columns: new[] { "OrganizationId", "PropertyTypeId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PropertySubTypes_PropertyTypeId",
                table: "PropertySubTypes",
                column: "PropertyTypeId");

            // 1) A 'General' sub type for every existing property type, plus the default examples for the
            //    standard types (same names the Ops portal seeds for new organisations).
            migrationBuilder.Sql(@"
INSERT INTO [PropertySubTypes] ([OrganizationId], [PropertyTypeId], [Name], [IsActive])
SELECT t.[OrganizationId], t.[Id], v.[Name], 1
FROM [PropertyTypes] t
CROSS APPLY (
    SELECT N'General' AS [Name]
    UNION ALL SELECT x.[Name] FROM (VALUES
        (N'Residential', N'Apartment'), (N'Residential', N'Gated estate'), (N'Residential', N'Standalone house'),
        (N'Commercial', N'Office block'), (N'Commercial', N'Mall'),
        (N'Industrial', N'Warehouse'), (N'Industrial', N'Factory'),
        (N'Retail', N'Shop'), (N'Retail', N'Supermarket')) AS x([TypeName], [Name])
    WHERE x.[TypeName] = t.[Name]
) v
WHERE NOT EXISTS (SELECT 1 FROM [PropertySubTypes] s
                  WHERE s.[OrganizationId] = t.[OrganizationId] AND s.[PropertyTypeId] = t.[Id] AND s.[Name] = v.[Name]);");

            // 2) Add the column as nullable and point every existing property at its type's 'General' sub type.
            migrationBuilder.AddColumn<int>(
                name: "PropertySubTypeId",
                table: "Properties",
                type: "int",
                nullable: true);

            migrationBuilder.Sql(@"
UPDATE p SET p.[PropertySubTypeId] = s.[Id]
FROM [Properties] p
INNER JOIN [PropertySubTypes] s
    ON s.[PropertyTypeId] = p.[PropertyTypeId] AND s.[OrganizationId] = p.[OrganizationId] AND s.[Name] = N'General'
WHERE p.[PropertySubTypeId] IS NULL;");

            // 3) Only now make it required.
            migrationBuilder.AlterColumn<int>(
                name: "PropertySubTypeId",
                table: "Properties",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Properties_PropertySubTypeId",
                table: "Properties",
                column: "PropertySubTypeId");

            migrationBuilder.AddForeignKey(
                name: "FK_Properties_PropertySubTypes_PropertySubTypeId",
                table: "Properties",
                column: "PropertySubTypeId",
                principalTable: "PropertySubTypes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Properties_PropertySubTypes_PropertySubTypeId",
                table: "Properties");

            migrationBuilder.DropTable(
                name: "PropertySubTypes");

            migrationBuilder.DropIndex(
                name: "IX_Properties_PropertySubTypeId",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "PropertySubTypeId",
                table: "Properties");
        }
    }
}
