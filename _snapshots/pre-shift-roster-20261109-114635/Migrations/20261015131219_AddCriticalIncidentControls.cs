using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddCriticalIncidentControls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AcknowledgedAt",
                table: "DigitalOB",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AcknowledgedBy",
                table: "DigitalOB",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CriticalAlertedAt",
                table: "DigitalOB",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CriticalEscalatedAt",
                table: "DigitalOB",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastAdminActionAt",
                table: "DigitalOB",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReadyForReviewAt",
                table: "DigitalOB",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReadyForReviewBy",
                table: "DigitalOB",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RecommendedResolveAt",
                table: "DigitalOB",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecommendedResolveBy",
                table: "DigitalOB",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecommendedResolveNote",
                table: "DigitalOB",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "IncidentUpdates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    DigitalOBId = table.Column<int>(type: "int", nullable: false),
                    Author = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    AuthorRole = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    PhotoPath = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncidentUpdates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IncidentUpdates_DigitalOB_DigitalOBId",
                        column: x => x.DigitalOBId,
                        principalTable: "DigitalOB",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IncidentUpdates_DigitalOBId_CreatedAt",
                table: "IncidentUpdates",
                columns: new[] { "DigitalOBId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IncidentUpdates");

            migrationBuilder.DropColumn(
                name: "AcknowledgedAt",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "AcknowledgedBy",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "CriticalAlertedAt",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "CriticalEscalatedAt",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "LastAdminActionAt",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "ReadyForReviewAt",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "ReadyForReviewBy",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "RecommendedResolveAt",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "RecommendedResolveBy",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "RecommendedResolveNote",
                table: "DigitalOB");
        }
    }
}
