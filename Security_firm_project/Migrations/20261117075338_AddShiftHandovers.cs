using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddShiftHandovers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ShiftHandovers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    SiteId = table.Column<int>(type: "int", nullable: false),
                    ShiftDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ShiftName = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ShiftStartUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ShiftEndUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    OutgoingGuardUserId = table.Column<int>(type: "int", nullable: true),
                    OutgoingGuardId = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    OutgoingAttendanceId = table.Column<int>(type: "int", nullable: true),
                    SiteStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    OutgoingNotes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    OutgoingChecklistJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SummaryJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SubmittedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    OutgoingCheckedOutAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ExtraMinutes = table.Column<int>(type: "int", nullable: true),
                    IncomingGuardUserId = table.Column<int>(type: "int", nullable: true),
                    IncomingGuardId = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    IncomingAttendanceId = table.Column<int>(type: "int", nullable: true),
                    IncomingCheckedInAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IncomingChecklistJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IncomingNotes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    TakenOverAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IssueOBId = table.Column<int>(type: "int", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    NoReliefAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UrgentAlertedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CoveredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    TimeToCoverMinutes = table.Column<int>(type: "int", nullable: true),
                    ReviewedBy = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    ReviewedRole = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShiftHandovers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ShiftHandovers_Site_SiteId",
                        column: x => x.SiteId,
                        principalTable: "Site",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SiteHandoverItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    SiteId = table.Column<int>(type: "int", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteHandoverItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteHandoverItems_Site_SiteId",
                        column: x => x.SiteId,
                        principalTable: "Site",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShiftHandovers_OrganizationId_Status_ShiftEndUtc",
                table: "ShiftHandovers",
                columns: new[] { "OrganizationId", "Status", "ShiftEndUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ShiftHandovers_OutgoingAttendanceId",
                table: "ShiftHandovers",
                column: "OutgoingAttendanceId");

            migrationBuilder.CreateIndex(
                name: "IX_ShiftHandovers_SiteId_ShiftEndUtc",
                table: "ShiftHandovers",
                columns: new[] { "SiteId", "ShiftEndUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SiteHandoverItems_OrganizationId_SiteId_SortOrder",
                table: "SiteHandoverItems",
                columns: new[] { "OrganizationId", "SiteId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_SiteHandoverItems_SiteId",
                table: "SiteHandoverItems",
                column: "SiteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ShiftHandovers");

            migrationBuilder.DropTable(
                name: "SiteHandoverItems");
        }
    }
}
