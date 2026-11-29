namespace CinemaPOS.Shared;

// 3 nhóm quyền đăng nhập duy nhất (mục 2.1 spec)
public static class Roles
{
    public const string RegionManager = "RegionManager";   // Quản lý khu vực
    public const string CinemaManager = "CinemaManager";   // Quản lý rạp
    public const string Staff = "Staff";                   // Nhân viên bán vé/bắp nước
}
