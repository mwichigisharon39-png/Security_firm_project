using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddShiftToSecurityPostGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SecurityPostGuards_SecurityPostId_GuardUserId",
                table: "SecurityPostGuards");

            migrationBuilder.AddColumn<string>(
                name: "Shift",
                table: "SecurityPostGuards",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SecurityPostGuards_SecurityPostId_GuardUserId_Shift",
                table: "SecurityPostGuards",
                columns: new[] { "SecurityPostId", "GuardUserId", "Shift" },
                unique: true);

            // Backfill: guards on a Day or Night post are stationed for that shift. Rows on an "Any" post stay NULL (= both shifts).
            // (EXEC so the statement still compiles when the whole migration is run as one idempotent script batch.)
            migrationBuilder.Sql(@"EXEC(N'UPDATE g SET g.Shift = p.Shift FROM SecurityPostGuards g INNER JOIN SecurityPosts p ON p.Id = g.SecurityPostId WHERE g.Shift IS NULL AND p.Shift IN (N''Day'', N''Night'')')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SecurityPostGuards_SecurityPostId_GuardUserId_Shift",
                table: "SecurityPostGuards");

            // A guard may now hold a post for both shifts (two rows); keep one row per guard and post before the old unique index returns.
            migrationBuilder.Sql(@"DELETE FROM SecurityPostGuards WHERE Id NOT IN (SELECT MIN(Id) FROM SecurityPostGuards GROUP BY SecurityPostId, GuardUserId)");

            migrationBuilder.DropColumn(
                name: "Shift",
                table: "SecurityPostGuards");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityPostGuards_SecurityPostId_GuardUserId",
                table: "SecurityPostGuards",
                columns: new[] { "SecurityPostId", "GuardUserId" },
                unique: true);
        }
    }
}
