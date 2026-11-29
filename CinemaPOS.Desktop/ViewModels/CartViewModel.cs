using System.Collections.ObjectModel;
using System.Net.Http;
using System.Windows;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

public enum CartLineKind { Ticket, Product }

// Một dòng trong giỏ (POS-07). Vé: 1 dòng = 1 ghế, vé đôi = 1 dòng 2 ghế.
public partial class CartLine : ObservableObject
{
    public CartLineKind Kind { get; init; }

    // ----- Vé -----
    public int ShowtimeId { get; init; }
    public List<int> SeatIds { get; init; } = [];
    public string SeatLabels { get; init; } = "";
    public string SeatType { get; init; } = "";
    public string MovieInfo { get; init; } = "";       // "Tên phim (2D) · 19:30 · Phòng 1"

    // ----- Bắp nước -----
    public int ProductId { get; init; }
    public int Available { get; set; }               // số lượng còn bán được lúc thêm vào giỏ

    [ObservableProperty] private int ticketTypeId;
    [ObservableProperty] private string ticketTypeName = "";

    // ----- Chung -----
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LineTotal))]
    private int quantity = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LineTotal))]
    private decimal unitPrice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LineTotal))]
    private decimal discount;

    public decimal LineTotal => UnitPrice * Quantity - Discount;

    public string Title => Kind == CartLineKind.Ticket ? $"{TicketTypeName} · Ghế {SeatLabels}" : TicketTypeName;
    public bool IsProduct => Kind == CartLineKind.Product;
    partial void OnTicketTypeNameChanged(string value) => OnPropertyChanged(nameof(Title));
}

// Giỏ hàng chung cho BOX và CON (POS-07 → POS-11)
public partial class CartViewModel : ObservableObject
{
    private readonly ApiClient _api;
    private readonly SessionStore _session;

    public ObservableCollection<CartLine> Lines { get; } = new();

    // Báo cho sơ đồ ghế tải lại khi giỏ trả ghế
    public event Action? SeatsChanged;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand), nameof(ChangeCommand),
        nameof(IncreaseQtyCommand), nameof(DecreaseQtyCommand))]
    private CartLine? selectedLine;

    [ObservableProperty] private string? message;

    public decimal TicketTotal => Lines.Where(l => l.Kind == CartLineKind.Ticket).Sum(l => l.UnitPrice * l.Quantity);
    public decimal ProductTotal => Lines.Where(l => l.Kind == CartLineKind.Product).Sum(l => l.UnitPrice * l.Quantity);
    public decimal DiscountTotal => Lines.Sum(l => l.Discount) + BenefitDiscount;
    public decimal GrandTotal => Math.Max(0, Lines.Sum(l => l.LineTotal) - BenefitDiscount);

    // ===== Thành viên (phím Member) =====
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MemberText), nameof(HasMember))]
    private MemberDto? member;
    public bool HasMember => Member is not null;
    public string MemberText => Member is null ? "Chưa gắn thành viên"
        : $"{Member.FullName} · {Member.Code} · {Member.Points:N0} điểm";

    [RelayCommand] private void ClearMember() => Member = null;

    // ===== Mã ưu đãi: Coupon / Voucher / PP-Card (tối đa 1 mã / đơn) =====
    [ObservableProperty] private string benefitCodeInput = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBenefit), nameof(BenefitText), nameof(BenefitDiscount))]
    private BenefitPreviewDto? appliedBenefit;
    public bool HasBenefit => AppliedBenefit is not null;
    public decimal BenefitDiscount => AppliedBenefit?.DiscountAmount ?? 0;
    public string BenefitText => AppliedBenefit is null ? ""
        : $"{AppliedBenefit.BenefitType} {AppliedBenefit.Code}: {AppliedBenefit.Description}";
    partial void OnAppliedBenefitChanged(BenefitPreviewDto? value) => RaiseTotals();

    [RelayCommand]
    private async Task ApplyBenefitAsync()
    {
        var code = BenefitCodeInput.Trim();
        if (code.Length == 0) { Message = "Nhập mã Coupon / Voucher / PP-Card."; return; }
        if (IsEmpty) { Message = "Giỏ hàng trống, chưa áp dụng mã được."; return; }
        try
        {
            AppliedBenefit = await _api.PreviewBenefitAsync(new BenefitPreviewRequest(code, BuildTicketLines(), BuildProductLines()));
            Message = $"Đã áp dụng {AppliedBenefit.Code}: giảm {AppliedBenefit.DiscountAmount:N0} đ.";
            BenefitCodeInput = "";
        }
        catch (ApiException ex) { Message = ex.Message; }          // TC-08: hiện lý do không áp dụng được
        catch (HttpRequestException) { Message = "Mất kết nối API."; }
    }

    [RelayCommand]
    private void RemoveBenefit()
    {
        AppliedBenefit = null;
        Message = "Đã bỏ mã ưu đãi.";
    }

    // Giỏ thay đổi → tính lại tiền giảm của mã đang áp dụng; không còn hợp lệ thì tự bỏ
    private int _revalidateVersion;
    private async void RevalidateBenefit()
    {
        if (AppliedBenefit is null) return;
        var version = ++_revalidateVersion;
        await Task.Delay(300);                         // gom nhiều thay đổi liên tiếp
        if (version != _revalidateVersion || AppliedBenefit is null) return;
        if (IsEmpty) { AppliedBenefit = null; return; }
        var code = AppliedBenefit.Code;
        try
        {
            AppliedBenefit = await _api.PreviewBenefitAsync(new BenefitPreviewRequest(code, BuildTicketLines(), BuildProductLines()));
        }
        catch (ApiException ex)
        {
            AppliedBenefit = null;
            Message = $"Đã bỏ mã {code}: {ex.Message}";
        }
        catch (HttpRequestException) { /* giữ nguyên, API sẽ kiểm tra lại khi thanh toán */ }
    }

    // Dữ liệu gửi API: chỉ loại vé, ghế, sản phẩm, số lượng — không gửi giá
    public List<CheckoutTicketLine> BuildTicketLines() =>
        Lines.Where(l => l.Kind == CartLineKind.Ticket)
             .Select(l => new CheckoutTicketLine(l.ShowtimeId, l.TicketTypeId, l.SeatIds)).ToList();

    public List<CheckoutProductLine> BuildProductLines() =>
        Lines.Where(l => l.Kind == CartLineKind.Product)
             .Select(l => new CheckoutProductLine(l.ProductId, l.Quantity)).ToList();

    // Sau khi thanh toán: làm trống giỏ, bỏ mã, giữ thành viên nhưng cập nhật điểm
    public void ResetAfterCheckout(int memberPoints)
    {
        Lines.Clear();
        AppliedBenefit = null;
        if (Member is not null) Member = Member with { Points = memberPoints };
    }
    public int TicketCount => Lines.Where(l => l.Kind == CartLineKind.Ticket).Sum(l => l.SeatIds.Count);
    public bool IsEmpty => Lines.Count == 0;

    // Hàm lấy giá do màn hình BOX cung cấp: (suất, loại vé, loại ghế) → giá; null nếu không áp dụng
    public Func<int, int, string, decimal?>? PriceLookup { get; set; }
    // Loại vé đang chọn ở khối giữa, dùng cho nút Change
    public Func<TicketTypeDto?>? ActiveTicketType { get; set; }

    public CartViewModel(ApiClient api, SessionStore session)
    {
        _api = api;
        _session = session;
        Lines.CollectionChanged += (_, _) => { RaiseTotals(); RevalidateBenefit(); };
    }

    public void AddTicket(SeatMapDto map, List<SeatDto> seats, TicketTypeDto type, decimal price)
    {
        Lines.Add(new CartLine
        {
            Kind = CartLineKind.Ticket,
            ShowtimeId = map.ShowtimeId,
            SeatIds = seats.Select(s => s.Id).ToList(),
            SeatLabels = string.Join("-", seats.OrderBy(s => s.Number).Select(s => $"{s.Row}{s.Number}")),
            SeatType = seats[0].SeatType,
            MovieInfo = $"{map.MovieTitle} ({map.Format}) · {map.StartAtLocal:HH:mm dd/MM} · {map.RoomName}",
            TicketTypeId = type.Id,
            TicketTypeName = type.Name,
            UnitPrice = price,
        });
    }

    // POS-12/13: thêm bắp nước; trùng sản phẩm thì cộng số lượng. Trả về thông báo lỗi hoặc null.
    public string? AddProduct(ProductDto p)
    {
        var line = Lines.FirstOrDefault(l => l.Kind == CartLineKind.Product && l.ProductId == p.Id);
        int inCart = line?.Quantity ?? 0;
        if (inCart + 1 > p.Available) return $"{p.Name} chỉ còn {p.Available} phần.";

        if (line is null)
        {
            line = new CartLine
            {
                Kind = CartLineKind.Product, ProductId = p.Id, Available = p.Available,
                TicketTypeName = p.Name, MovieInfo = p.IsCombo ? p.ComboDescription : "", UnitPrice = p.Price,
            };
            Lines.Add(line);
        }
        else
        {
            line.Available = p.Available;
            line.Quantity++;
            RevalidateBenefit();
        }
        SelectedLine = line;
        RaiseTotals();
        return null;
    }

    public int QuantityInCart(int productId) =>
        Lines.Where(l => l.Kind == CartLineKind.Product && l.ProductId == productId).Sum(l => l.Quantity);

    // POS-11 Select: tăng/giảm số lượng dòng đang chọn (vé: dùng "Chọn nhanh ghế")
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void IncreaseQty()
    {
        var line = SelectedLine!;
        if (!line.IsProduct) { Message = "Vé tính theo ghế: hãy chọn thêm ghế trên sơ đồ."; return; }
        if (line.Quantity + 1 > line.Available) { Message = $"Chỉ còn {line.Available} phần."; return; }
        line.Quantity++;
        RaiseTotals();
        RevalidateBenefit();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DecreaseQty()
    {
        var line = SelectedLine!;
        if (!line.IsProduct) { Message = "Vé tính theo ghế: bấm Delete để bỏ vé."; return; }
        if (line.Quantity <= 1) { Lines.Remove(line); return; }
        line.Quantity--;
        RaiseTotals();
        RevalidateBenefit();
    }

    // Ghế được bỏ giữ từ sơ đồ ghế → bỏ dòng vé tương ứng
    public void RemoveSeats(int showtimeId, IEnumerable<int> seatIds)
    {
        var ids = seatIds.ToHashSet();
        foreach (var line in Lines.Where(l => l.Kind == CartLineKind.Ticket && l.ShowtimeId == showtimeId
                                              && l.SeatIds.Any(ids.Contains)).ToList())
            Lines.Remove(line);
    }

    public bool ContainsSeat(int showtimeId, int seatId) =>
        Lines.Any(l => l.Kind == CartLineKind.Ticket && l.ShowtimeId == showtimeId && l.SeatIds.Contains(seatId));

    // POS-08 Delete: xóa dòng đang chọn; xóa vé thì trả ghế đang giữ
    private bool HasSelection() => SelectedLine is not null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteAsync()
    {
        var line = SelectedLine!;
        if (line.Kind == CartLineKind.Ticket)
        {
            try { await _api.ReleaseAsync(new HoldRequest(line.ShowtimeId, _session.CartId, line.SeatIds)); }
            catch (Exception ex) when (ex is ApiException or HttpRequestException) { Message = ex.Message; return; }
        }
        Lines.Remove(line);
        SeatsChanged?.Invoke();
    }

    // POS-09 Delete All: xóa cả giỏ sau khi xác nhận, trả toàn bộ ghế
    [RelayCommand]
    private async Task DeleteAllAsync()
    {
        if (IsEmpty) return;
        if (MessageBox.Show("Xóa toàn bộ giỏ hàng và trả lại các ghế đang giữ?", "Delete All",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try { await _api.ReleaseCartAsync(_session.CartId); }
        catch (Exception ex) when (ex is ApiException or HttpRequestException) { Message = ex.Message; return; }
        Lines.Clear();
        SeatsChanged?.Invoke();
    }

    // POS-10 Change: đổi dòng vé đang chọn sang loại vé đang chọn ở khối giữa, tính lại giá
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Change()
    {
        var line = SelectedLine!;
        if (line.Kind != CartLineKind.Ticket) { Message = "Với bắp nước, dùng nút + / − để đổi số lượng."; return; }
        var type = ActiveTicketType?.Invoke();
        if (type is null) { Message = "Chọn loại vé mới ở khối giữa trước khi bấm Change."; return; }
        if (type.Id == line.TicketTypeId) { Message = "Dòng này đã là loại vé đó."; return; }
        if (type.IsCouple != (line.SeatType == "Couple"))
        {
            Message = type.IsCouple ? "Vé đôi chỉ áp dụng cho ghế đôi." : "Ghế đôi chỉ bán vé Couple / Couple U22.";
            return;
        }
        var price = PriceLookup?.Invoke(line.ShowtimeId, type.Id, line.SeatType);
        if (price is null) { Message = "Không có giá cho loại vé này."; return; }

        line.TicketTypeId = type.Id;
        line.TicketTypeName = type.Name;
        line.UnitPrice = price.Value;
        Message = $"Đã đổi ghế {line.SeatLabels} sang vé {type.Name}.";
        RaiseTotals();
        RevalidateBenefit();
    }

    private void RaiseTotals()
    {
        OnPropertyChanged(nameof(TicketTotal));
        OnPropertyChanged(nameof(ProductTotal));
        OnPropertyChanged(nameof(DiscountTotal));
        OnPropertyChanged(nameof(GrandTotal));
        OnPropertyChanged(nameof(TicketCount));
        OnPropertyChanged(nameof(IsEmpty));
    }
}
