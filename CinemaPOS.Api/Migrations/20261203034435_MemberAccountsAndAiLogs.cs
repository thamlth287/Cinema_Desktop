using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinemaPOS.Api.Migrations
{
    /// <inheritdoc />
    public partial class MemberAccountsAndAiLogs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PasswordHash",
                table: "Members",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ToolCallsJson",
                table: "ChatMessages",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Reason",
                table: "AiQueryLogs",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PasswordHash",
                table: "Members");

            migrationBuilder.DropColumn(
                name: "ToolCallsJson",
                table: "ChatMessages");

            migrationBuilder.DropColumn(
                name: "Reason",
                table: "AiQueryLogs");
        }
    }
}
