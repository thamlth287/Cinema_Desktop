using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CinemaPOS.Customer;

public static class Galaxy
{
    private static readonly HashSet<string> Photos = new(StringComparer.OrdinalIgnoreCase)
    {
        "ban_nhac_ben_kia_cau_trailer.jpg",
        "bay_dieu_qua_thung_lung_trailer.jpg",
        "bay_phut_truoc_binh_minh_trailer.jpg",
        "bep_nho_ngay_mua_trailer.jpg",
        "biet_doi_ngan_ha_trailer.jpg",
        "chu_nghia_huong_lac.jpg",
        "chuyen_xe_qua_deo_may_trailer.jpg",
        "cuoc_dua_cuoi_cung_trailer.jpg",
        "dem_khong_ngu_trailer.jpg",
        "duong_dua_dom_dom_trailer.jpg",
        "hanh_tinh_bap_rang_trailer.jpg",
        "ho_so_can_gac_so_bay_trailer.jpg",
        "mat_ma_rung_suong_trailer.jpg",
        "mua_gio_tren_san_thuong_trailer.jpg",
        "mua_he_o_pho_co_trailer.jpg",
        "nguoi_gac_den_cuoi_dao_trailer.jpg",
        "nhung_nguoi_tin_loai_bo_biet_bay_trailer.jpg",
        "quan_mi_mo_luc_nua_dem_trailer.jpg",
        "tan_so_sao_bang_trailer.jpg",
        "thanh_pho_duoi_mat_ho_trailer.jpg",
        "tiem_anh_cuoi_hem_trailer.jpg",
        "tram_cuoi_mua_tuyet_trailer.jpg",
    };

    internal static IEnumerable<string> PhotoNames => Photos;

    public static readonly Uri Earth = new("pack://application:,,,/CinemaPOS.Customer;component/Assets/Images/Backgrounds/earth-horizon-bg.jpg");
    public static Brush Horizon { get; } = new ImageBrush(new BitmapImage(Earth)) { Stretch = Stretch.UniformToFill };

    public static Uri? LocalPhoto(string? path, bool wide = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var name = System.IO.Path.GetFileName(path.Split('?')[0]);
        var folder = wide ? "Backdrops" : "Movies";
        return Photos.Contains(name)
            ? new Uri($"pack://application:,,,/CinemaPOS.Customer;component/Assets/Images/{folder}/{name.ToLowerInvariant()}")
            : null;
    }
}
