using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinemaPOS.Api.Migrations
{
    /// <inheritdoc />
    public partial class CustomerBookingHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CustomerCartId",
                table: "OnlineBookings",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_OnlineBookings_CustomerCartId",
                table: "OnlineBookings",
                column: "CustomerCartId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OnlineBookings_CustomerCartId",
                table: "OnlineBookings");

            migrationBuilder.DropColumn(
                name: "CustomerCartId",
                table: "OnlineBookings");
        }
    }
}
