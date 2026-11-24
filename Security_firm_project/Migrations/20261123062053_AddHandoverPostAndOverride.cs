using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddHandoverPostAndOverride : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "OverriddenAt",
                table: "ShiftHandovers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OverriddenBy",
                table: "ShiftHandovers",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OverrideReason",
                table: "ShiftHandovers",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SecurityPostId",
                table: "ShiftHandovers",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SecurityPostId",
                table: "PropertyHandoverItems",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShiftHandovers_SecurityPostId",
                table: "ShiftHandovers",
                column: "SecurityPostId");

            migrationBuilder.CreateIndex(
                name: "IX_PropertyHandoverItems_SecurityPostId",
                table: "PropertyHandoverItems",
                column: "SecurityPostId");

            migrationBuilder.AddForeignKey(
                name: "FK_PropertyHandoverItems_SecurityPosts_SecurityPostId",
                table: "PropertyHandoverItems",
                column: "SecurityPostId",
                principalTable: "SecurityPosts",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ShiftHandovers_SecurityPosts_SecurityPostId",
                table: "ShiftHandovers",
                column: "SecurityPostId",
                principalTable: "SecurityPosts",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PropertyHandoverItems_SecurityPosts_SecurityPostId",
                table: "PropertyHandoverItems");

            migrationBuilder.DropForeignKey(
                name: "FK_ShiftHandovers_SecurityPosts_SecurityPostId",
                table: "ShiftHandovers");

            migrationBuilder.DropIndex(
                name: "IX_ShiftHandovers_SecurityPostId",
                table: "ShiftHandovers");

            migrationBuilder.DropIndex(
                name: "IX_PropertyHandoverItems_SecurityPostId",
                table: "PropertyHandoverItems");

            migrationBuilder.DropColumn(
                name: "OverriddenAt",
                table: "ShiftHandovers");

            migrationBuilder.DropColumn(
                name: "OverriddenBy",
                table: "ShiftHandovers");

            migrationBuilder.DropColumn(
                name: "OverrideReason",
                table: "ShiftHandovers");

            migrationBuilder.DropColumn(
                name: "SecurityPostId",
                table: "ShiftHandovers");

            migrationBuilder.DropColumn(
                name: "SecurityPostId",
                table: "PropertyHandoverItems");
        }
    }
}
