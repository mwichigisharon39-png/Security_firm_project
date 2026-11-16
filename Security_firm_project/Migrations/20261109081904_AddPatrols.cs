using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddPatrols : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PatrolCheckpoints",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    SiteId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    Latitude = table.Column<double>(type: "float", nullable: true),
                    Longitude = table.Column<double>(type: "float", nullable: true),
                    RadiusMeters = table.Column<int>(type: "int", nullable: false),
                    Token = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PatrolCheckpoints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PatrolCheckpoints_Site_SiteId",
                        column: x => x.SiteId,
                        principalTable: "Site",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PatrolRoutes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    SiteId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Shift = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    FrequencyMode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    IntervalHours = table.Column<int>(type: "int", nullable: true),
                    AnchorTime = table.Column<TimeSpan>(type: "time", nullable: true),
                    FixedTimes = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    AllowedMinutes = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PatrolRoutes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PatrolRoutes_Site_SiteId",
                        column: x => x.SiteId,
                        principalTable: "Site",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PatrolRounds",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    SiteId = table.Column<int>(type: "int", nullable: false),
                    PatrolRouteId = table.Column<int>(type: "int", nullable: true),
                    RouteName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    GuardId = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    GuardUserId = table.Column<int>(type: "int", nullable: true),
                    StartedBy = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    ScheduledFor = table.Column<DateTime>(type: "datetime2", nullable: true),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DueAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FinishedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Shift = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    TotalPoints = table.Column<int>(type: "int", nullable: false),
                    DonePoints = table.Column<int>(type: "int", nullable: false),
                    MissedList = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DigitalOBId = table.Column<int>(type: "int", nullable: true),
                    LateAlertedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AlertedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PatrolRounds", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PatrolRounds_PatrolRoutes_PatrolRouteId",
                        column: x => x.PatrolRouteId,
                        principalTable: "PatrolRoutes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PatrolRounds_Site_SiteId",
                        column: x => x.SiteId,
                        principalTable: "Site",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PatrolRouteCheckpoints",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PatrolRouteId = table.Column<int>(type: "int", nullable: false),
                    PatrolCheckpointId = table.Column<int>(type: "int", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PatrolRouteCheckpoints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PatrolRouteCheckpoints_PatrolCheckpoints_PatrolCheckpointId",
                        column: x => x.PatrolCheckpointId,
                        principalTable: "PatrolCheckpoints",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PatrolRouteCheckpoints_PatrolRoutes_PatrolRouteId",
                        column: x => x.PatrolRouteId,
                        principalTable: "PatrolRoutes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PatrolScans",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    PatrolRoundId = table.Column<int>(type: "int", nullable: false),
                    PatrolCheckpointId = table.Column<int>(type: "int", nullable: true),
                    CheckpointName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    Method = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ScannedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Latitude = table.Column<double>(type: "float", nullable: true),
                    Longitude = table.Column<double>(type: "float", nullable: true),
                    AccuracyMeters = table.Column<double>(type: "float", nullable: true),
                    DistanceMeters = table.Column<double>(type: "float", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PhotoPath = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PatrolScans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PatrolScans_PatrolCheckpoints_PatrolCheckpointId",
                        column: x => x.PatrolCheckpointId,
                        principalTable: "PatrolCheckpoints",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PatrolScans_PatrolRounds_PatrolRoundId",
                        column: x => x.PatrolRoundId,
                        principalTable: "PatrolRounds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PatrolCheckpoints_SiteId_IsActive_SortOrder",
                table: "PatrolCheckpoints",
                columns: new[] { "SiteId", "IsActive", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_PatrolCheckpoints_Token",
                table: "PatrolCheckpoints",
                column: "Token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PatrolRounds_OrganizationId_Status_StartedAt",
                table: "PatrolRounds",
                columns: new[] { "OrganizationId", "Status", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PatrolRounds_PatrolRouteId_ScheduledFor",
                table: "PatrolRounds",
                columns: new[] { "PatrolRouteId", "ScheduledFor" });

            migrationBuilder.CreateIndex(
                name: "IX_PatrolRounds_SiteId_StartedAt",
                table: "PatrolRounds",
                columns: new[] { "SiteId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PatrolRouteCheckpoints_PatrolCheckpointId",
                table: "PatrolRouteCheckpoints",
                column: "PatrolCheckpointId");

            migrationBuilder.CreateIndex(
                name: "IX_PatrolRouteCheckpoints_PatrolRouteId_PatrolCheckpointId",
                table: "PatrolRouteCheckpoints",
                columns: new[] { "PatrolRouteId", "PatrolCheckpointId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PatrolRoutes_SiteId_IsActive",
                table: "PatrolRoutes",
                columns: new[] { "SiteId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_PatrolScans_PatrolCheckpointId",
                table: "PatrolScans",
                column: "PatrolCheckpointId");

            migrationBuilder.CreateIndex(
                name: "IX_PatrolScans_PatrolRoundId_PatrolCheckpointId",
                table: "PatrolScans",
                columns: new[] { "PatrolRoundId", "PatrolCheckpointId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PatrolRouteCheckpoints");

            migrationBuilder.DropTable(
                name: "PatrolScans");

            migrationBuilder.DropTable(
                name: "PatrolCheckpoints");

            migrationBuilder.DropTable(
                name: "PatrolRounds");

            migrationBuilder.DropTable(
                name: "PatrolRoutes");
        }
    }
}
