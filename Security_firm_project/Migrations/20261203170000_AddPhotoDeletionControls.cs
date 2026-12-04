using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <summary>
    /// Photo deletion controls: per-property Auto / Manual photo deletion, a company photo storage limit with 80% / 100% notice times,
    /// a deletion log, the open photo notice per property, a download log, and PhotoRemoved flags on patrol scans and incident updates.
    /// The default keep period becomes 30 days, and properties still on 14 days move to 30.
    /// </summary>
    public partial class AddPhotoDeletionControls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(name: "PhotoRetentionDays", table: "Properties", type: "int", nullable: false, defaultValue: 30,
                oldClrType: typeof(int), oldType: "int", oldDefaultValue: 14);
            migrationBuilder.AddColumn<string>(name: "PhotoDeletionMode", table: "Properties", type: "nvarchar(10)", maxLength: 10, nullable: false, defaultValue: "Auto");
            migrationBuilder.Sql("UPDATE Properties SET PhotoRetentionDays = 30 WHERE PhotoRetentionDays = 14;");

            migrationBuilder.AddColumn<int>(name: "PhotoStorageLimitMb", table: "Organizations", type: "int", nullable: false, defaultValue: 2048);
            migrationBuilder.AddColumn<DateTime>(name: "PhotoStorageNotified80At", table: "Organizations", type: "datetime2", nullable: true);
            migrationBuilder.AddColumn<DateTime>(name: "PhotoStorageNotified100At", table: "Organizations", type: "datetime2", nullable: true);

            migrationBuilder.AddColumn<bool>(name: "PhotoRemoved", table: "PatrolScans", type: "bit", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<bool>(name: "PhotoRemoved", table: "IncidentUpdates", type: "bit", nullable: false, defaultValue: false);

            migrationBuilder.CreateTable(
                name: "PhotoDeletionLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    PropertyId = table.Column<int>(type: "int", nullable: true),
                    BatchId = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DeletedByUserId = table.Column<int>(type: "int", nullable: true),
                    DeletedByName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    DeletedByRole = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Mode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PhotoKind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    SourceTable = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    SourceId = table.Column<int>(type: "int", nullable: true),
                    TakenAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SubjectLabel = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    OriginalPath = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    StampCaption = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true)
                },
                constraints: table => table.PrimaryKey("PK_PhotoDeletionLogs", x => x.Id));

            migrationBuilder.CreateTable(
                name: "PhotoRetentionNotices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    PropertyId = table.Column<int>(type: "int", nullable: false),
                    PhotoCount = table.Column<int>(type: "int", nullable: false),
                    CheckInCount = table.Column<int>(type: "int", nullable: false),
                    IncidentCount = table.Column<int>(type: "int", nullable: false),
                    ResolutionCount = table.Column<int>(type: "int", nullable: false),
                    PatrolCount = table.Column<int>(type: "int", nullable: false),
                    NoticeSentAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ScheduledDeleteAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    HeldUntil = table.Column<DateTime>(type: "datetime2", nullable: true),
                    HeldDays = table.Column<int>(type: "int", nullable: true),
                    RespondedByUserId = table.Column<int>(type: "int", nullable: true),
                    RespondedByName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    RespondedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PhotoKeys = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table => table.PrimaryKey("PK_PhotoRetentionNotices", x => x.Id));

            migrationBuilder.CreateTable(
                name: "PhotoDownloadLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    PropertyId = table.Column<int>(type: "int", nullable: true),
                    DownloadedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DownloadedByUserId = table.Column<int>(type: "int", nullable: true),
                    DownloadedByName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    DownloadedByRole = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    FolderPath = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    PhotoCount = table.Column<int>(type: "int", nullable: false),
                    ByteCount = table.Column<long>(type: "bigint", nullable: false),
                    OriginalPath = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true)
                },
                constraints: table => table.PrimaryKey("PK_PhotoDownloadLogs", x => x.Id));

            migrationBuilder.CreateIndex(name: "IX_PhotoDeletionLogs_OrganizationId_PropertyId_DeletedAt", table: "PhotoDeletionLogs",
                columns: new[] { "OrganizationId", "PropertyId", "DeletedAt" });
            migrationBuilder.CreateIndex(name: "IX_PhotoRetentionNotices_PropertyId_Status", table: "PhotoRetentionNotices",
                columns: new[] { "PropertyId", "Status" });
            migrationBuilder.CreateIndex(name: "IX_PhotoDownloadLogs_OrganizationId_PropertyId_DownloadedAt", table: "PhotoDownloadLogs",
                columns: new[] { "OrganizationId", "PropertyId", "DownloadedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "PhotoDeletionLogs");
            migrationBuilder.DropTable(name: "PhotoRetentionNotices");
            migrationBuilder.DropTable(name: "PhotoDownloadLogs");
            migrationBuilder.DropColumn(name: "PhotoRemoved", table: "IncidentUpdates");
            migrationBuilder.DropColumn(name: "PhotoRemoved", table: "PatrolScans");
            migrationBuilder.DropColumn(name: "PhotoStorageNotified100At", table: "Organizations");
            migrationBuilder.DropColumn(name: "PhotoStorageNotified80At", table: "Organizations");
            migrationBuilder.DropColumn(name: "PhotoStorageLimitMb", table: "Organizations");
            migrationBuilder.DropColumn(name: "PhotoDeletionMode", table: "Properties");
            migrationBuilder.AlterColumn<int>(name: "PhotoRetentionDays", table: "Properties", type: "int", nullable: false, defaultValue: 14,
                oldClrType: typeof(int), oldType: "int", oldDefaultValue: 30);
        }
    }
}
