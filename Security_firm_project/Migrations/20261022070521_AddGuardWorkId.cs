using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddGuardWorkId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "WorkId",
                table: "Users",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            // Backfill existing guards from their login username "Name.WorkId" (text after the last dot).
            // Only suffixes that are unique within the organization are copied, so the unique index below cannot fail.
            migrationBuilder.Sql(@"
;WITH c AS (
    SELECT Id, OrganizationId, RIGHT(Username, CASE WHEN CHARINDEX('.', REVERSE(Username)) > 1 THEN CHARINDEX('.', REVERSE(Username)) - 1 ELSE 0 END) AS W
    FROM Users
    WHERE Role = 'Guard' AND WorkId IS NULL AND Username IS NOT NULL
      AND CHARINDEX('.', REVERSE(Username)) BETWEEN 2 AND 31
      AND CHARINDEX('.', REVERSE(Username)) < LEN(Username)
),
d AS (
    SELECT Id, W, COUNT(*) OVER (PARTITION BY OrganizationId, W) AS N FROM c
)
UPDATE u SET WorkId = d.W
FROM Users u JOIN d ON u.Id = d.Id
WHERE d.N = 1 AND LTRIM(RTRIM(d.W)) <> '';");

            migrationBuilder.CreateIndex(
                name: "IX_Users_OrganizationId_WorkId",
                table: "Users",
                columns: new[] { "OrganizationId", "WorkId" },
                unique: true,
                filter: "[WorkId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_OrganizationId_WorkId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "WorkId",
                table: "Users");
        }
    }
}
