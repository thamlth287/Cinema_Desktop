using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinemaPOS.Api.Migrations
{
    /// <summary>Loại vé khách chọn cho từng ghế đang giữ online (Adult, U22, Children, Couple, Couple U22).</summary>
    public partial class SeatHoldTicketType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TicketTypeCode",
                table: "SeatHolds",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TicketTypeCode",
                table: "SeatHolds");
        }
    }
}
