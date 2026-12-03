using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CinemaPOS.Api.Migrations
{
    /// <inheritdoc />
    public partial class MovieTrailers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TrailerFileName",
                table: "Movies",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE m SET TrailerFileName = t.FileName
                FROM Movies AS m JOIN (VALUES
                    (N'Hành Tinh Bắp Rang', N'hanh_tinh_bap_rang_trailer.mp4'),
                    (N'Đêm Không Ngủ', N'dem_khong_ngu_trailer.mp4'),
                    (N'Biệt Đội Ngân Hà', N'biet_doi_ngan_ha_trailer.mp4'),
                    (N'Mùa Hè Ở Phố Cổ', N'mua_he_o_pho_co_trailer.mp4'),
                    (N'Cuộc Đua Cuối Cùng', N'cuoc_dua_cuoi_cung_trailer.mp4'),
                    (N'Tiệm Ảnh Cuối Hẻm', N'tiem_anh_cuoi_hem_trailer.mp4'),
                    (N'Tần Số Sao Băng', N'tan_so_sao_bang_trailer.mp4'),
                    (N'Chuyến Xe Qua Đèo Mây', N'chuyen_xe_qua_deo_may_trailer.mp4'),
                    (N'Hồ Sơ Căn Gác Số Bảy', N'ho_so_can_gac_so_bay_trailer.mp4'),
                    (N'Mùa Gió Trên Sân Thượng', N'mua_gio_tren_san_thuong_trailer.mp4')
                ) AS t(Title, FileName) ON m.Title = t.Title
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TrailerFileName",
                table: "Movies");
        }
    }
}
