using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <summary>
    /// Assisted check-in and check-out: a site manager or supervisor records the check-in / check-out for a guard whose phone cannot be used.
    /// Stores who helped (FK Users, no cascade), the reason, an optional note, and whether the guard confirmed their name and work ID.
    /// </summary>
    public partial class AddAssistedCheckIn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(name: "AssistedByUserId", table: "Attendance", type: "int", nullable: true);
            migrationBuilder.AddColumn<string>(name: "AssistReason", table: "Attendance", type: "nvarchar(30)", maxLength: 30, nullable: true);
            migrationBuilder.AddColumn<string>(name: "AssistNote", table: "Attendance", type: "nvarchar(300)", maxLength: 300, nullable: true);
            migrationBuilder.AddColumn<bool>(name: "AssistConfirmed", table: "Attendance", type: "bit", nullable: true);
            migrationBuilder.AddColumn<int>(name: "CheckOutAssistedByUserId", table: "Attendance", type: "int", nullable: true);
            migrationBuilder.AddColumn<string>(name: "CheckOutAssistReason", table: "Attendance", type: "nvarchar(30)", maxLength: 30, nullable: true);
            migrationBuilder.AddColumn<string>(name: "CheckOutAssistNote", table: "Attendance", type: "nvarchar(300)", maxLength: 300, nullable: true);

            migrationBuilder.CreateIndex(name: "IX_Attendance_AssistedByUserId", table: "Attendance", column: "AssistedByUserId");
            migrationBuilder.CreateIndex(name: "IX_Attendance_CheckOutAssistedByUserId", table: "Attendance", column: "CheckOutAssistedByUserId");

            migrationBuilder.AddForeignKey(name: "FK_Attendance_Users_AssistedByUserId", table: "Attendance", column: "AssistedByUserId",
                principalTable: "Users", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
            migrationBuilder.AddForeignKey(name: "FK_Attendance_Users_CheckOutAssistedByUserId", table: "Attendance", column: "CheckOutAssistedByUserId",
                principalTable: "Users", principalColumn: "Id", onDelete: ReferentialAction.NoAction);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(name: "FK_Attendance_Users_AssistedByUserId", table: "Attendance");
            migrationBuilder.DropForeignKey(name: "FK_Attendance_Users_CheckOutAssistedByUserId", table: "Attendance");
            migrationBuilder.DropIndex(name: "IX_Attendance_AssistedByUserId", table: "Attendance");
            migrationBuilder.DropIndex(name: "IX_Attendance_CheckOutAssistedByUserId", table: "Attendance");
            migrationBuilder.DropColumn(name: "AssistedByUserId", table: "Attendance");
            migrationBuilder.DropColumn(name: "AssistReason", table: "Attendance");
            migrationBuilder.DropColumn(name: "AssistNote", table: "Attendance");
            migrationBuilder.DropColumn(name: "AssistConfirmed", table: "Attendance");
            migrationBuilder.DropColumn(name: "CheckOutAssistedByUserId", table: "Attendance");
            migrationBuilder.DropColumn(name: "CheckOutAssistReason", table: "Attendance");
            migrationBuilder.DropColumn(name: "CheckOutAssistNote", table: "Attendance");
        }
    }
}
