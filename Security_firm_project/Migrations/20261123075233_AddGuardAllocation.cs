using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddGuardAllocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GuardShiftRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    PropertyId = table.Column<int>(type: "int", nullable: false),
                    ShiftName = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    DateFrom = table.Column<DateTime>(type: "date", nullable: false),
                    DateTo = table.Column<DateTime>(type: "date", nullable: false),
                    ExtraGuards = table.Column<int>(type: "int", nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: true),
                    Priority = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Source = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    RequestedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReviewedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    FulfilledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsPermanent = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuardShiftRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GuardShiftRequests_Properties_PropertyId",
                        column: x => x.PropertyId,
                        principalTable: "Properties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GuardShiftRequests_SecurityPosts_PostId",
                        column: x => x.PostId,
                        principalTable: "SecurityPosts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PropertyShiftRequirements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    PropertyId = table.Column<int>(type: "int", nullable: false),
                    ShiftName = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    DayType = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    RequiredGuards = table.Column<int>(type: "int", nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: true),
                    EffectiveFrom = table.Column<DateTime>(type: "date", nullable: false),
                    EffectiveTo = table.Column<DateTime>(type: "date", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PropertyShiftRequirements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PropertyShiftRequirements_Properties_PropertyId",
                        column: x => x.PropertyId,
                        principalTable: "Properties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PropertyShiftRequirements_SecurityPosts_PostId",
                        column: x => x.PostId,
                        principalTable: "SecurityPosts",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_GuardShiftRequests_OrganizationId_Status_DateFrom",
                table: "GuardShiftRequests",
                columns: new[] { "OrganizationId", "Status", "DateFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_GuardShiftRequests_PostId",
                table: "GuardShiftRequests",
                column: "PostId");

            migrationBuilder.CreateIndex(
                name: "IX_GuardShiftRequests_PropertyId",
                table: "GuardShiftRequests",
                column: "PropertyId");

            migrationBuilder.CreateIndex(
                name: "IX_PropertyShiftRequirements_PostId",
                table: "PropertyShiftRequirements",
                column: "PostId");

            migrationBuilder.CreateIndex(
                name: "IX_PropertyShiftRequirements_PropertyId_ShiftName_DayType_PostId_EffectiveFrom",
                table: "PropertyShiftRequirements",
                columns: new[] { "PropertyId", "ShiftName", "DayType", "PostId", "EffectiveFrom" },
                unique: true);
            // Seed the per shift / day type headcount from Property.DayGuardsRequired / NightGuardsRequired so numbers do not change on day one.
            // Idempotent: only inserts rows that do not exist yet. Shifts = the property's own shift names, else Day + Night.
            migrationBuilder.Sql(@"
;WITH Shifts AS (
    SELECT p.Id AS PropertyId, p.OrganizationId, p.DayGuardsRequired AS DayN, p.NightGuardsRequired AS NightN, s.ShiftName
    FROM Properties p
    CROSS APPLY (
        SELECT DISTINCT sd.ShiftName FROM ShiftDefinitions sd WHERE sd.PropertyId = p.Id AND sd.HolidayId IS NULL
        UNION
        SELECT v.n FROM (VALUES (N'Day'), (N'Night')) v(n)
        WHERE NOT EXISTS (SELECT 1 FROM ShiftDefinitions sd2 WHERE sd2.PropertyId = p.Id AND sd2.HolidayId IS NULL)
    ) s
), DT AS (SELECT v.t FROM (VALUES (N'Weekday'), (N'Weekend'), (N'Holiday')) v(t))
INSERT INTO PropertyShiftRequirements (OrganizationId, PropertyId, ShiftName, DayType, RequiredGuards, PostId, EffectiveFrom, EffectiveTo, UpdatedBy, UpdatedAt)
SELECT s.OrganizationId, s.PropertyId, s.ShiftName, dt.t,
       CASE WHEN LOWER(s.ShiftName) LIKE N'%night%' OR LOWER(s.ShiftName) LIKE N'%evening%' THEN s.NightN ELSE s.DayN END,
       NULL, CAST('2000-01-01' AS date), NULL, N'migration seed', SYSUTCDATETIME()
FROM Shifts s CROSS JOIN DT dt
WHERE NOT EXISTS (SELECT 1 FROM PropertyShiftRequirements r
                  WHERE r.PropertyId = s.PropertyId AND r.ShiftName = s.ShiftName AND r.DayType = dt.t AND r.PostId IS NULL);
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GuardShiftRequests");

            migrationBuilder.DropTable(
                name: "PropertyShiftRequirements");
        }
    }
}
