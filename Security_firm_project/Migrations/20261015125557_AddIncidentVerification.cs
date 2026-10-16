using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddIncidentVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "FollowUpDueAt",
                table: "DigitalOB",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "OverdueNotifiedAt",
                table: "DigitalOB",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReopenCount",
                table: "DigitalOB",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ResolutionPhotoPath",
                table: "DigitalOB",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResolvedBy",
                table: "DigitalOB",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerificationNote",
                table: "DigitalOB",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerificationStatus",
                table: "DigitalOB",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "VerifiedAt",
                table: "DigitalOB",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerifiedBy",
                table: "DigitalOB",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);
            // Existing resolved incidents predate follow-up verification: treat them as verified (legacy).
            migrationBuilder.Sql("UPDATE [DigitalOB] SET [VerificationStatus] = 'Verified', [VerifiedBy] = 'Legacy (pre-verification)' WHERE [Status] = 'Resolved' AND [VerificationStatus] IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FollowUpDueAt",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "OverdueNotifiedAt",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "ReopenCount",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "ResolutionPhotoPath",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "ResolvedBy",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "VerificationNote",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "VerificationStatus",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "VerifiedAt",
                table: "DigitalOB");

            migrationBuilder.DropColumn(
                name: "VerifiedBy",
                table: "DigitalOB");
        }
    }
}
