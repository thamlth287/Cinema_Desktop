using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Desktop.Services;

// Giữ thông tin phiên đăng nhập trong bộ nhớ (tắt app là mất)
public class SessionStore
{
    public LoginResponse? Current { get; private set; }
    public bool IsLoggedIn => Current is not null;

    // Mã giỏ hàng của phiên bán hàng; ghế giữ được gắn với mã này
    public Guid CartId { get; private set; } = Guid.NewGuid();

    public void Start(LoginResponse login)
    {
        Current = login;
        CartId = Guid.NewGuid();
    }

    // Sau mỗi đơn thanh toán xong thì bắt đầu giỏ mới
    public void NewCart() => CartId = Guid.NewGuid();

    public void Clear() => Current = null;
}
