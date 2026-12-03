namespace CinemaPOS.Api.Entities;

// Gộp Employees + Accounts của spec thành 1 bảng cho đơn giản
public class Employee {
    public int Id { get; set; }
    public string Code { get; set; } = "";          // mã nhân viên dùng để đăng nhập
    public string FullName { get; set; } = "";
    public string JobTitle { get; set; } = "";      // trưởng rạp, quản lý kho, nhân viên... (chỉ là hồ sơ)
    public string Role { get; set; } = "";          // 1 trong 3 giá trị của CinemaPOS.Shared.Roles
    public string Phone { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public int? CinemaId { get; set; }              // Staff, CinemaManager
    public int? RegionId { get; set; }              // RegionManager
    public Cinema? Cinema { get; set; }
    public Region? Region { get; set; }
}

public class PosTerminal {
    public int Id { get; set; }
    public string Code { get; set; } = "";          // TerminalId hiển thị, ví dụ POS-01
    public string Name { get; set; } = "";
    public string Counter { get; set; } = "";       // quầy / vị trí
    public int CinemaId { get; set; }
    public string Status { get; set; } = TerminalStatus.Offline;
    public DateTime? LastSeenAtUtc { get; set; }
    public int? CurrentEmployeeId { get; set; }     // nhân viên đang đăng nhập
    public bool AcceptingOrders { get; set; } = true;   // MGR-06: quản lý tạm ngưng nhận đơn mới
    public DateTime? SessionsRevokedAtUtc { get; set; } // MGR-06: phiên đăng nhập trước thời điểm này bị đăng xuất từ xa
    public Cinema Cinema { get; set; } = null!;
}

public static class TerminalStatus {
    public const string Online = "Online";
    public const string Offline = "Offline";
    public const string Locked = "Locked";
}

// Quản lý rạp cấp quyền cho nhân viên dùng một máy POS trong khoảng thời gian
public class PosAccessGrant {
    public int Id { get; set; }
    public int TerminalId { get; set; }
    public int EmployeeId { get; set; }
    public DateTime ValidFromUtc { get; set; }
    public DateTime ValidToUtc { get; set; }
    public bool IsRevoked { get; set; }
    public Guid? ShiftId { get; set; }
    public PosTerminal Terminal { get; set; } = null!;
    public Employee Employee { get; set; } = null!;
}

// MGR-05/06: nhật ký lệnh quản lý gửi tới máy POS (khóa, mở khóa...)
public class PosCommand {
    public int Id { get; set; }
    public int TerminalId { get; set; }
    public int IssuerEmployeeId { get; set; }
    public string Action { get; set; } = "";        // Lock / Unlock / Logout / PauseOrders / ResumeOrders / Notify
    public string? Message { get; set; }            // nội dung thông báo gửi tới máy POS
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? DeliveredAtUtc { get; set; }   // thời điểm máy POS nhận thông báo qua heartbeat
}
