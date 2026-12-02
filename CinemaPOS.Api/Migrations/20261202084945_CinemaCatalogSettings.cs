using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinemaPOS.Api.Migrations
{
    /// <inheritdoc />
    public partial class CinemaCatalogSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsVisible",
                table: "ProductStocks",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SaleCategory",
                table: "ProductStocks",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SaleName",
                table: "ProductStocks",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SalePrice",
                table: "ProductStocks",
                type: "decimal(18,0)",
                precision: 18,
                scale: 0,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OwnerCinemaId",
                table: "Products",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsVisible",
                table: "ProductStocks");

            migrationBuilder.DropColumn(
                name: "SaleCategory",
                table: "ProductStocks");

            migrationBuilder.DropColumn(
                name: "SaleName",
                table: "ProductStocks");

            migrationBuilder.DropColumn(
                name: "SalePrice",
                table: "ProductStocks");

            migrationBuilder.DropColumn(
                name: "OwnerCinemaId",
                table: "Products");
        }
    }
}
