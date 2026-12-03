using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinemaPOS.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoteTerminalControl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AcceptingOrders",
                table: "PosTerminals",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SessionsRevokedAtUtc",
                table: "PosTerminals",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeliveredAtUtc",
                table: "PosCommands",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Message",
                table: "PosCommands",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PosCommands_TerminalId_DeliveredAtUtc",
                table: "PosCommands",
                columns: new[] { "TerminalId", "DeliveredAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PosCommands_TerminalId_DeliveredAtUtc",
                table: "PosCommands");

            migrationBuilder.DropColumn(
                name: "AcceptingOrders",
                table: "PosTerminals");

            migrationBuilder.DropColumn(
                name: "SessionsRevokedAtUtc",
                table: "PosTerminals");

            migrationBuilder.DropColumn(
                name: "DeliveredAtUtc",
                table: "PosCommands");

            migrationBuilder.DropColumn(
                name: "Message",
                table: "PosCommands");
        }
    }
}
