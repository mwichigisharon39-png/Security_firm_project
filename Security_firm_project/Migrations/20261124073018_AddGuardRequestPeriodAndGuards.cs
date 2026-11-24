using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddGuardRequestPeriodAndGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "EndDate",
                table: "GuardShiftRequests",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "GuardShiftRequestGuards",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RequestId = table.Column<int>(type: "int", nullable: false),
                    GuardUserId = table.Column<int>(type: "int", nullable: false),
                    PreviousPropertyId = table.Column<int>(type: "int", nullable: true),
                    AssignedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReminderSentAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Decision = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    DecidedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuardShiftRequestGuards", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GuardShiftRequestGuards_GuardShiftRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "GuardShiftRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GuardShiftRequestGuards_GuardUserId_Decision",
                table: "GuardShiftRequestGuards",
                columns: new[] { "GuardUserId", "Decision" });

            migrationBuilder.CreateIndex(
                name: "IX_GuardShiftRequestGuards_RequestId_GuardUserId",
                table: "GuardShiftRequestGuards",
                columns: new[] { "RequestId", "GuardUserId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GuardShiftRequestGuards");

            migrationBuilder.DropColumn(
                name: "EndDate",
                table: "GuardShiftRequests");
        }
    }
}
