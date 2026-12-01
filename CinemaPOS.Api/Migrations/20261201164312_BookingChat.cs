using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinemaPOS.Api.Migrations
{
    /// <inheritdoc />
    public partial class BookingChat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "SeatHolds",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "POS");

            migrationBuilder.AddColumn<string>(
                name: "Channel",
                table: "Orders",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "POS");

            migrationBuilder.Sql("UPDATE SeatHolds SET Source = 'WEB' WHERE TerminalId = 0");
            migrationBuilder.Sql("UPDATE Orders SET Channel = 'WEB' WHERE Id IN (SELECT OrderId FROM OnlineBookings)");

            migrationBuilder.CreateTable(
                name: "ChatMessages",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CartId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Question = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Tool = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Answer = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ShowtimeId = table.Column<int>(type: "int", nullable: true),
                    DraftKey = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DraftJson = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChatMessages", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessages_CartId_Id",
                table: "ChatMessages",
                columns: new[] { "CartId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ChatMessages_DraftKey",
                table: "ChatMessages",
                column: "DraftKey",
                unique: true,
                filter: "[DraftKey] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChatMessages");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "SeatHolds");

            migrationBuilder.DropColumn(
                name: "Channel",
                table: "Orders");
        }
    }
}
