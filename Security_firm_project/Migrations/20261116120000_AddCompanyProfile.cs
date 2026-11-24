using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AccountStatus",
                table: "Organizations",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Address",
                table: "Organizations",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CompanyCode",
                table: "Organizations",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LogoPath",
                table: "Organizations",
                type: "nvarchar(260)",
                maxLength: 260,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubscriptionRenewsOn",
                table: "Organizations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubscriptionStatus",
                table: "Organizations",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE Organizations SET Address = '' WHERE Address IS NULL;
                UPDATE Organizations SET SubscriptionStatus = 'None' WHERE SubscriptionStatus IS NULL;
                UPDATE Organizations SET AccountStatus = CASE WHEN IsActive = 1 THEN 'Active' ELSE 'Suspended' END WHERE AccountStatus IS NULL;
                UPDATE Organizations SET CompanyCode = 'SC-' + RIGHT('00000' + CAST(Id AS varchar(10)), 5) WHERE CompanyCode IS NULL OR CompanyCode = '';
                """);

            migrationBuilder.AlterColumn<string>(
                name: "AccountStatus",
                table: "Organizations",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Address",
                table: "Organizations",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(300)",
                oldMaxLength: 300,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CompanyCode",
                table: "Organizations",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "SubscriptionStatus",
                table: "Organizations",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Organizations_CompanyCode",
                table: "Organizations",
                column: "CompanyCode",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Organizations_CompanyCode",
                table: "Organizations");

            migrationBuilder.DropColumn(name: "AccountStatus", table: "Organizations");
            migrationBuilder.DropColumn(name: "Address", table: "Organizations");
            migrationBuilder.DropColumn(name: "CompanyCode", table: "Organizations");
            migrationBuilder.DropColumn(name: "LogoPath", table: "Organizations");
            migrationBuilder.DropColumn(name: "SubscriptionRenewsOn", table: "Organizations");
            migrationBuilder.DropColumn(name: "SubscriptionStatus", table: "Organizations");
        }
    }
}
