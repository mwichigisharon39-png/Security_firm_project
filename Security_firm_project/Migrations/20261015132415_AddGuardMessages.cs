using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class AddGuardMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GuardMessages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    GuardUserId = table.Column<int>(type: "int", nullable: false),
                    GuardName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    SenderUserId = table.Column<int>(type: "int", nullable: true),
                    SenderName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    DigitalOBId = table.Column<int>(type: "int", nullable: true),
                    AttendanceDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    BulkKey = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    CcNote = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    SentAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReadAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AcknowledgedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ResponseText = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ResponseAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuardMessages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GuardMessageCopies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    GuardMessageId = table.Column<int>(type: "int", nullable: false),
                    SupervisorUserId = table.Column<int>(type: "int", nullable: false),
                    SupervisorName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    ReadAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuardMessageCopies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GuardMessageCopies_GuardMessages_GuardMessageId",
                        column: x => x.GuardMessageId,
                        principalTable: "GuardMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GuardMessageReplies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    GuardMessageId = table.Column<int>(type: "int", nullable: false),
                    AuthorUserId = table.Column<int>(type: "int", nullable: true),
                    Author = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    AuthorRole = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Body = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GuardMessageReplies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GuardMessageReplies_GuardMessages_GuardMessageId",
                        column: x => x.GuardMessageId,
                        principalTable: "GuardMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GuardMessageCopies_GuardMessageId",
                table: "GuardMessageCopies",
                column: "GuardMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_GuardMessageCopies_SupervisorUserId_ReadAt",
                table: "GuardMessageCopies",
                columns: new[] { "SupervisorUserId", "ReadAt" });

            migrationBuilder.CreateIndex(
                name: "IX_GuardMessageReplies_GuardMessageId_CreatedAt",
                table: "GuardMessageReplies",
                columns: new[] { "GuardMessageId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_GuardMessages_OrganizationId_GuardUserId_SentAt",
                table: "GuardMessages",
                columns: new[] { "OrganizationId", "GuardUserId", "SentAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GuardMessageCopies");

            migrationBuilder.DropTable(
                name: "GuardMessageReplies");

            migrationBuilder.DropTable(
                name: "GuardMessages");
        }
    }
}
