using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddPropertySupervisors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PropertySupervisors",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PropertyId = table.Column<int>(type: "int", nullable: false),
                    SupervisorUserId = table.Column<int>(type: "int", nullable: false),
                    IsMain = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PropertySupervisors", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PropertySupervisors_Properties_PropertyId",
                        column: x => x.PropertyId,
                        principalTable: "Properties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PropertySupervisors_Users_SupervisorUserId",
                        column: x => x.SupervisorUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PropertySupervisors_PropertyId_Main",
                table: "PropertySupervisors",
                column: "PropertyId",
                unique: true,
                filter: "[IsMain] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_PropertySupervisors_PropertyId_SupervisorUserId",
                table: "PropertySupervisors",
                columns: new[] { "PropertyId", "SupervisorUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PropertySupervisors_SupervisorUserId",
                table: "PropertySupervisors",
                column: "SupervisorUserId");

            // Backfill. 1) every property's current main supervisor (Properties.SupervisorUserId) becomes IsMain = 1.
            migrationBuilder.Sql(Dyn("""
                INSERT INTO [PropertySupervisors] ([PropertyId], [SupervisorUserId], [IsMain], [CreatedAt])
                SELECT p.[Id], p.[SupervisorUserId], 1, SYSUTCDATETIME()
                FROM [Properties] p
                WHERE p.[SupervisorUserId] IS NOT NULL
                  AND NOT EXISTS (SELECT 1 FROM [PropertySupervisors] ps WHERE ps.[PropertyId] = p.[Id] AND ps.[SupervisorUserId] = p.[SupervisorUserId]);
                """));

            // 2) every supervisor's allocated property (Users.AssignedPropertyId) becomes a covering link (IsMain = 0) unless they are already main there.
            migrationBuilder.Sql(Dyn("""
                INSERT INTO [PropertySupervisors] ([PropertyId], [SupervisorUserId], [IsMain], [CreatedAt])
                SELECT u.[AssignedPropertyId], u.[Id], 0, SYSUTCDATETIME()
                FROM [Users] u
                WHERE u.[Role] = N'Supervisor' AND u.[AssignedPropertyId] IS NOT NULL
                  AND EXISTS (SELECT 1 FROM [Properties] p WHERE p.[Id] = u.[AssignedPropertyId])
                  AND NOT EXISTS (SELECT 1 FROM [PropertySupervisors] ps WHERE ps.[PropertyId] = u.[AssignedPropertyId] AND ps.[SupervisorUserId] = u.[Id]);
                """));
        }

        /// <summary>Runs the SQL as its own dynamic batch (the generated idempotent script would otherwise compile it before the new table exists).</summary>
        private static string Dyn(string sql) => "EXEC(N'" + sql.Replace("'", "''") + "');";

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PropertySupervisors");
        }
    }
}
