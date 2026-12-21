using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinemaPOS.Api.Migrations
{
    /// <inheritdoc />
    public partial class CustomerSeatReferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_TicketSeats_SeatId",
                table: "TicketSeats",
                column: "SeatId");

            migrationBuilder.CreateIndex(
                name: "IX_SeatHolds_SeatId",
                table: "SeatHolds",
                column: "SeatId");

            migrationBuilder.AddForeignKey(
                name: "FK_SeatHolds_Seats_SeatId",
                table: "SeatHolds",
                column: "SeatId",
                principalTable: "Seats",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SeatHolds_Showtimes_ShowtimeId",
                table: "SeatHolds",
                column: "ShowtimeId",
                principalTable: "Showtimes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_TicketSeats_Seats_SeatId",
                table: "TicketSeats",
                column: "SeatId",
                principalTable: "Seats",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TicketSeats_Showtimes_ShowtimeId",
                table: "TicketSeats",
                column: "ShowtimeId",
                principalTable: "Showtimes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_SeatHolds_Seats_SeatId",
                table: "SeatHolds");

            migrationBuilder.DropForeignKey(
                name: "FK_SeatHolds_Showtimes_ShowtimeId",
                table: "SeatHolds");

            migrationBuilder.DropForeignKey(
                name: "FK_TicketSeats_Seats_SeatId",
                table: "TicketSeats");

            migrationBuilder.DropForeignKey(
                name: "FK_TicketSeats_Showtimes_ShowtimeId",
                table: "TicketSeats");

            migrationBuilder.DropIndex(
                name: "IX_TicketSeats_SeatId",
                table: "TicketSeats");

            migrationBuilder.DropIndex(
                name: "IX_SeatHolds_SeatId",
                table: "SeatHolds");
        }
    }
}
