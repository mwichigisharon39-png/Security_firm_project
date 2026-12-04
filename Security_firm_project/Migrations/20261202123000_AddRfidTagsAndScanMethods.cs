using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <summary>
    /// Patrol scan methods per company (QR / RFID / NFC ticks, all on by default, at least one on) and the RfidTags table of
    /// cards, fobs and tags linked to checkpoints (one active row per UID in a company).
    /// </summary>
    public partial class AddRfidTagsAndScanMethods : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowNfcScan",
                table: "Organizations",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "AllowQrScan",
                table: "Organizations",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "AllowRfidScan",
                table: "Organizations",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.Sql("ALTER TABLE [Organizations] ADD CONSTRAINT [CK_Organizations_ScanMethod] CHECK ([AllowQrScan] = 1 OR [AllowRfidScan] = 1 OR [AllowNfcScan] = 1);");

            migrationBuilder.CreateTable(
                name: "RfidTags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    Uid = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Technology = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Form = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PatrolCheckpointId = table.Column<int>(type: "int", nullable: true),
                    PropertyId = table.Column<int>(type: "int", nullable: true),
                    Label = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    AddedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AddedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    DeactivatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeactivatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    DeactivateReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RfidTags", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RfidTags_PatrolCheckpoints_PatrolCheckpointId",
                        column: x => x.PatrolCheckpointId,
                        principalTable: "PatrolCheckpoints",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RfidTags_OrganizationId_Technology_Uid",
                table: "RfidTags",
                columns: new[] { "OrganizationId", "Technology", "Uid" });

            migrationBuilder.CreateIndex(
                name: "IX_RfidTags_OrganizationId_Uid_Active",
                table: "RfidTags",
                columns: new[] { "OrganizationId", "Uid" },
                unique: true,
                filter: "[IsActive] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_RfidTags_PatrolCheckpointId",
                table: "RfidTags",
                column: "PatrolCheckpointId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RfidTags");

            migrationBuilder.Sql("ALTER TABLE [Organizations] DROP CONSTRAINT [CK_Organizations_ScanMethod];");

            migrationBuilder.DropColumn(
                name: "AllowNfcScan",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "AllowQrScan",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "AllowRfidScan",
                table: "Organizations");
        }
    }
}
