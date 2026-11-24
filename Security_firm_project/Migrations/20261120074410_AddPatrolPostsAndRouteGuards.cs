using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddPatrolPostsAndRouteGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PatrolCheckpointId",
                table: "SecurityPosts",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PatrolRouteGuards",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PatrolRouteId = table.Column<int>(type: "int", nullable: false),
                    GuardUserId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PatrolRouteGuards", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PatrolRouteGuards_PatrolRoutes_PatrolRouteId",
                        column: x => x.PatrolRouteId,
                        principalTable: "PatrolRoutes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PatrolRouteGuards_Users_GuardUserId",
                        column: x => x.GuardUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SecurityPostGuards",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SecurityPostId = table.Column<int>(type: "int", nullable: false),
                    GuardUserId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SecurityPostGuards", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SecurityPostGuards_SecurityPosts_SecurityPostId",
                        column: x => x.SecurityPostId,
                        principalTable: "SecurityPosts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SecurityPostGuards_Users_GuardUserId",
                        column: x => x.GuardUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Filtered unique index (one post per checkpoint). Dynamic batch: the generated .sql script would otherwise compile the filter before the new column exists.
            migrationBuilder.Sql(Dyn("CREATE UNIQUE INDEX [IX_SecurityPosts_PatrolCheckpointId_Linked] ON [SecurityPosts] ([PatrolCheckpointId]) WHERE [PatrolCheckpointId] IS NOT NULL;"));

            migrationBuilder.CreateIndex(
                name: "IX_PatrolRouteGuards_GuardUserId",
                table: "PatrolRouteGuards",
                column: "GuardUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PatrolRouteGuards_PatrolRouteId_GuardUserId",
                table: "PatrolRouteGuards",
                columns: new[] { "PatrolRouteId", "GuardUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SecurityPostGuards_GuardUserId",
                table: "SecurityPostGuards",
                column: "GuardUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SecurityPostGuards_SecurityPostId_GuardUserId",
                table: "SecurityPostGuards",
                columns: new[] { "SecurityPostId", "GuardUserId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_SecurityPosts_PatrolCheckpoints_PatrolCheckpointId",
                table: "SecurityPosts",
                column: "PatrolCheckpointId",
                principalTable: "PatrolCheckpoints",
                principalColumn: "Id");

            // Backfill: each route's current AssignedGuardUserId becomes its first allocated guard (the column stays as a mirror for one release).
            migrationBuilder.Sql(Dyn("""
                INSERT INTO [PatrolRouteGuards] ([PatrolRouteId], [GuardUserId], [CreatedAt])
                SELECT r.[Id], r.[AssignedGuardUserId], SYSUTCDATETIME()
                FROM [PatrolRoutes] r
                WHERE r.[AssignedGuardUserId] IS NOT NULL
                  AND EXISTS (SELECT 1 FROM [Users] u WHERE u.[Id] = r.[AssignedGuardUserId])
                  AND NOT EXISTS (SELECT 1 FROM [PatrolRouteGuards] g WHERE g.[PatrolRouteId] = r.[Id] AND g.[GuardUserId] = r.[AssignedGuardUserId]);
                """));
        }
        /// <summary>Runs the SQL as its own dynamic batch (the generated idempotent script would otherwise compile it before the new table exists).</summary>
        private static string Dyn(string sql) => "EXEC(N'" + sql.Replace("'", "''") + "');";

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SecurityPosts_PatrolCheckpoints_PatrolCheckpointId",
                table: "SecurityPosts");

            migrationBuilder.DropTable(
                name: "PatrolRouteGuards");

            migrationBuilder.DropTable(
                name: "SecurityPostGuards");

            migrationBuilder.DropIndex(
                name: "IX_SecurityPosts_PatrolCheckpointId_Linked",
                table: "SecurityPosts");

            migrationBuilder.DropColumn(
                name: "PatrolCheckpointId",
                table: "SecurityPosts");
        }
    }
}
