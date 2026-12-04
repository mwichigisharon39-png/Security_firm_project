using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <summary>
    /// One patrol scan method per property: Organizations.DefaultScanMethod (QR, NFC or RFID) replaces the three company ticks,
    /// and Properties.ScanMethod (null = company default) lets a property use its own. Existing companies keep working as before:
    /// QR when QR was ticked, otherwise the first ticked method.
    /// </summary>
    public partial class OneScanMethodPerProperty : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DefaultScanMethod",
                table: "Organizations",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "QR");

            migrationBuilder.AddColumn<string>(
                name: "ScanMethod",
                table: "Properties",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.Sql("UPDATE [Organizations] SET [DefaultScanMethod] = CASE WHEN [AllowQrScan] = 1 THEN 'QR' WHEN [AllowNfcScan] = 1 THEN 'NFC' ELSE 'RFID' END;");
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

            migrationBuilder.Sql("ALTER TABLE [Organizations] ADD CONSTRAINT [CK_Organizations_DefaultScanMethod] CHECK ([DefaultScanMethod] IN ('QR', 'NFC', 'RFID'));");
            migrationBuilder.Sql("ALTER TABLE [Properties] ADD CONSTRAINT [CK_Properties_ScanMethod] CHECK ([ScanMethod] IS NULL OR [ScanMethod] IN ('QR', 'NFC', 'RFID'));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE [Properties] DROP CONSTRAINT [CK_Properties_ScanMethod];");
            migrationBuilder.Sql("ALTER TABLE [Organizations] DROP CONSTRAINT [CK_Organizations_DefaultScanMethod];");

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

            migrationBuilder.Sql("UPDATE [Organizations] SET [AllowQrScan] = CASE WHEN [DefaultScanMethod] = 'QR' THEN 1 ELSE 0 END, [AllowNfcScan] = CASE WHEN [DefaultScanMethod] = 'NFC' THEN 1 ELSE 0 END, [AllowRfidScan] = CASE WHEN [DefaultScanMethod] = 'RFID' THEN 1 ELSE 0 END;");
            migrationBuilder.Sql("ALTER TABLE [Organizations] ADD CONSTRAINT [CK_Organizations_ScanMethod] CHECK ([AllowQrScan] = 1 OR [AllowRfidScan] = 1 OR [AllowNfcScan] = 1);");

            migrationBuilder.DropColumn(
                name: "DefaultScanMethod",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "ScanMethod",
                table: "Properties");
        }
    }
}
