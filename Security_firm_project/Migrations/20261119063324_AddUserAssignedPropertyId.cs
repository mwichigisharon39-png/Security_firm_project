using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddUserAssignedPropertyId : Migration
    {
        /// <summary>Runs the SQL as its own dynamic batch (the generated idempotent script would otherwise compile it before the new column exists).</summary>
        private static string Dyn(string sql) => "EXEC(N'" + sql.Replace("'", "''") + "');";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AssignedPropertyId",
                table: "Users",
                type: "int",
                nullable: true);

            // Backfill: allocate every user to the property their old AssignedProperty text names, but only on an exact
            // (case-insensitive, trimmed) name match inside the user's own organisation AND only when exactly one property of
            // that organisation has that name. Unmatched or ambiguous (duplicate-name) users stay NULL (unallocated) and are listed
            // by the report query in the rollout notes. For matched users the mirror text is set to the property's exact name.
            migrationBuilder.Sql(Dyn("""
                UPDATE u SET u.AssignedPropertyId = m.PropertyId, u.AssignedProperty = m.PropertyName
                FROM [Users] u
                CROSS APPLY (
                    SELECT MIN(p.Id) AS PropertyId, MIN(p.Name) AS PropertyName, COUNT(*) AS Cnt
                    FROM [Properties] p
                    WHERE p.OrganizationId = u.OrganizationId
                      AND LOWER(LTRIM(RTRIM(p.Name))) = LOWER(LTRIM(RTRIM(u.AssignedProperty)))
                ) m
                WHERE u.AssignedPropertyId IS NULL
                  AND u.OrganizationId IS NOT NULL
                  AND LTRIM(RTRIM(ISNULL(u.AssignedProperty, N''))) <> N''
                  AND m.Cnt = 1;
                """));
            migrationBuilder.CreateIndex(
                name: "IX_Users_AssignedPropertyId",
                table: "Users",
                column: "AssignedPropertyId");

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Properties_AssignedPropertyId",
                table: "Users",
                column: "AssignedPropertyId",
                principalTable: "Properties",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_Properties_AssignedPropertyId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_AssignedPropertyId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AssignedPropertyId",
                table: "Users");
        }
    }
}
