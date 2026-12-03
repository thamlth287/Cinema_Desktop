using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net.Http;
using System.Windows;
using System.Windows.Data;
using CinemaPOS.Desktop.Views;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

// Nút loại vé ở khối giữa (POS-03)
public partial class TicketTypeOption(TicketTypeDto type, decimal? fromPrice) : ObservableObject
{
    public TicketTypeDto Type { get; } = type;
    public string Name => Type.Name;
    public string PriceText => fromPrice is decimal p ? $"{p:N0} đ" : "—";
    [ObservableProperty] private bool isActive;
}

// Màn hình bán vé (tab BOX): suất chiếu + loại vé + sơ đồ ghế + giỏ hàng
public partial class ShowtimeListViewModel : ObservableObject, IDisposable
{
    private readonly ApiClient _api;
    private readonly SessionStore _session;
    private readonly Dictionary<int, PriceListDto> _priceCache = new();

    public ObservableCollection<ShowtimeDto> Showtimes { get; } = new();
    public ICollectionView ShowtimesView { get; }   // nhóm/sắp xếp mà không đổi dữ liệu gốc (POS-01)

    public SeatMapViewModel SeatMap { get; }
    public CartViewModel Cart { get; }
    public ConcessionViewModel Con { get; }   // tab CON dùng chung giỏ
    public ObservableCollection<TicketTypeOption> TicketTypes { get; } = new();

    [ObservableProperty] private ShowtimeDto? selectedShowtime;
    [ObservableProperty] private DateTime selectedDate = DateTime.Today;
    [ObservableProperty] private string viewMode = "Movie";   // Movie / Time / Room
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private string statusText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsIdCheck))]
    private TicketTypeOption? activeType;

    // U22/Children: nhân viên xác nhận đã kiểm tra giấy tờ (BR-04, không mặc định hợp lệ)
    [ObservableProperty] private bool idChecked;
    public bool NeedsIdCheck => ActiveType?.Type.RequiresIdCheck == true;

    [ObservableProperty] private int quickQuantity = 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? errorMessage;
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public ShowtimeListViewModel(ApiClient api, SessionStore session, SeatMapViewModel seatMap,
                                 CartViewModel cart, ConcessionViewModel con)
    {
        _api = api;
        _session = session;
        SeatMap = seatMap;
        Cart = cart;
        Con = con;
        Con.Cart = cart;
        ShowtimesView = CollectionViewSource.GetDefaultView(Showtimes);
        ApplyViewMode();

        // Nối sơ đồ ghế ↔ giỏ hàng
        SeatMap.BeforeHold = ValidateSeatForActiveType;
        SeatMap.SeatsHeld += OnSeatsHeld;
        SeatMap.SeatsReleased += (showtimeId, ids) => Cart.RemoveSeats(showtimeId, ids);
        SeatMap.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SeatMap.Map)) SyncCartWithMap(); };
        Cart.SeatsChanged += () => _ = SeatMap.RefreshNowAsync();
        Cart.PriceLookup = LookupPrice;
        Cart.ActiveTicketType = () => ActiveType?.Type;
    }

    // ===== Suất chiếu =====
    partial void OnSelectedDateChanged(DateTime value) => _ = LoadAsync();
    partial void OnViewModeChanged(string value) => ApplyViewMode();

    [RelayCommand]
    private void SetViewMode(string mode) => ViewMode = mode;

    partial void OnSelectedShowtimeChanged(ShowtimeDto? value)
    {
        if (value is null) return;
        _ = OpenShowtimeAsync(value.Id);
    }

    [RelayCommand]
    private void WatchTrailer()
    {
        if (SelectedShowtime is not { HasTrailer: true } show) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                _api.TrailerUri(show.MovieId).AbsoluteUri) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            ErrorMessage = "Không thể mở trình duyệt để phát trailer.";
        }
    }

    private async Task OpenShowtimeAsync(int showtimeId)
    {
        await LoadPricesAsync(showtimeId);
        await SeatMap.OpenAsync(showtimeId);
    }

    // Mở màn hình POS: tải suất chiếu và danh mục bắp nước
    public Task InitializeAsync() => Task.WhenAll(LoadAsync(), Con.LoadAsync());

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            var items = await _api.GetShowtimesAsync(SelectedDate);
            Showtimes.Clear();
            foreach (var s in items) Showtimes.Add(s);
            StatusText = $"{items.Count} suất chiếu ngày {SelectedDate:dd/MM/yyyy}";
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        catch (HttpRequestException) { ErrorMessage = "Không kết nối được API. Hãy chạy CinemaPOS.Api trước (dotnet run)."; }
        catch (TaskCanceledException) { ErrorMessage = "API phản hồi quá lâu."; }
        finally { IsLoading = false; }
    }

    private void ApplyViewMode()
    {
        using (ShowtimesView.DeferRefresh())
        {
            ShowtimesView.GroupDescriptions.Clear();
            ShowtimesView.SortDescriptions.Clear();
            switch (ViewMode)
            {
                case "Movie":
                    ShowtimesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ShowtimeDto.MovieTitle)));
                    ShowtimesView.SortDescriptions.Add(new SortDescription(nameof(ShowtimeDto.MovieTitle), ListSortDirection.Ascending));
                    break;
                case "Room":
                    ShowtimesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ShowtimeDto.RoomName)));
                    ShowtimesView.SortDescriptions.Add(new SortDescription(nameof(ShowtimeDto.RoomName), ListSortDirection.Ascending));
                    break;
            }
            ShowtimesView.SortDescriptions.Add(new SortDescription(nameof(ShowtimeDto.StartAtLocal), ListSortDirection.Ascending));
        }
    }

    // ===== Loại vé & giá (POS-03) =====
    private async Task LoadPricesAsync(int showtimeId)
    {
        try
        {
            var list = await _api.GetPriceListAsync(showtimeId);
            _priceCache[showtimeId] = list;

            var activeCode = ActiveType?.Type.Code;
            TicketTypes.Clear();
            foreach (var t in list.TicketTypes)
            {
                // Giá hiển thị trên nút = giá ghế thường (vé đôi: ghế đôi)
                var seatType = t.IsCouple ? "Couple" : "Standard";
                var price = list.Prices.FirstOrDefault(p => p.TicketTypeId == t.Id && p.SeatType == seatType)?.Price;
                TicketTypes.Add(new TicketTypeOption(t, price));
            }
            SelectType(TicketTypes.FirstOrDefault(o => o.Type.Code == activeCode) ?? TicketTypes.FirstOrDefault());
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException) { ErrorMessage = ex.Message; }
    }

    [RelayCommand]
    private void SelectType(TicketTypeOption? option)
    {
        foreach (var o in TicketTypes) o.IsActive = o == option;
        ActiveType = option;
        IdChecked = false;
    }

    private decimal? LookupPrice(int showtimeId, int ticketTypeId, string seatType) =>
        _priceCache.TryGetValue(showtimeId, out var list)
            ? list.Prices.FirstOrDefault(p => p.TicketTypeId == ticketTypeId && p.SeatType == seatType)?.Price
            : null;

    // Kiểm tra loại vé đang chọn có bán được cho ghế này không (BR-03, BR-04)
    private string? ValidateSeatForActiveType(SeatDto seat)
    {
        if (ActiveType is null) return "Chọn loại vé trước khi chọn ghế.";
        var type = ActiveType.Type;
        if (type.IsCouple && seat.SeatType != "Couple") return "Vé đôi chỉ bán cho ghế đôi (hàng H).";
        if (!type.IsCouple && seat.SeatType == "Couple") return "Ghế đôi chỉ bán vé Couple / Couple U22.";
        if (type.RequiresIdCheck && !IdChecked) return $"Vé {type.Name}: hãy kiểm tra giấy tờ và tích xác nhận trước.";
        if (LookupPrice(SeatMap.Map!.ShowtimeId, type.Id, seat.SeatType) is null)
            return $"Chưa cấu hình giá {type.Name} cho ghế {seat.SeatType}.";
        return null;
    }

    private void OnSeatsHeld(SeatMapDto map, List<List<SeatDto>> tickets)
    {
        var type = ActiveType!.Type;
        foreach (var seats in tickets)
        {
            if (Cart.ContainsSeat(map.ShowtimeId, seats[0].Id)) continue;
            var price = LookupPrice(map.ShowtimeId, type.Id, seats[0].SeatType) ?? 0;
            Cart.AddTicket(map, seats, type, price);
        }
    }

    // Ghế trong giỏ đã hết hạn giữ (không còn "máy này giữ") → bỏ khỏi giỏ
    private void SyncCartWithMap()
    {
        var m = SeatMap.Map;
        if (m is null) return;
        var mine = m.Seats.Where(s => s.Status == SeatStatus.HeldByMe).Select(s => s.Id).ToHashSet();
        var lost = Cart.Lines.Where(l => l.Kind == CartLineKind.Ticket && l.ShowtimeId == m.ShowtimeId
                                         && !l.SeatIds.All(mine.Contains)).ToList();
        if (lost.Count == 0) return;
        foreach (var l in lost) Cart.Lines.Remove(l);
        Cart.Message = $"Hết thời gian giữ, đã bỏ {lost.Count} vé khỏi giỏ: {string.Join(", ", lost.Select(l => l.SeatLabels))}.";
    }

    // POS-05 Select: nhập số lượng → hệ thống đề xuất ghế liền nhau
    [RelayCommand]
    private Task QuickSelectAsync() =>
        SeatMap.SuggestAndHoldAsync(QuickQuantity, ActiveType?.Type.IsCouple == true);

    [RelayCommand] private void IncQuantity() => QuickQuantity = Math.Min(QuickQuantity + 1, 10);
    [RelayCommand] private void DecQuantity() => QuickQuantity = Math.Max(QuickQuantity - 1, 1);

    // ===== Thanh toán (POS-16 → POS-18) =====
    [RelayCommand]
    private async Task PayAsync()
    {
        if (Cart.IsEmpty) { Cart.Message = "Giỏ hàng trống."; return; }

        // Gửi giỏ lên API; API tự tính lại giá, app chỉ gửi loại vé, ghế, sản phẩm, số lượng
        var template = new CheckoutRequest(
            Guid.Empty, _session.CartId, Cart.BuildTicketLines(), Cart.BuildProductLines(), [],
            Cart.Member?.Id, Cart.AppliedBenefit?.Code);

        var vm = new PaymentViewModel(_api, template, Cart.GrandTotal);
        var dlg = new PaymentWindow(vm) { Owner = Application.Current.MainWindow };
        if (dlg.ShowDialog() != true || vm.Result is null) return;

        // Thành công: làm trống giỏ, bắt đầu giỏ mới, cập nhật ghế (đỏ) và tồn kho
        Cart.ResetAfterCheckout(vm.Result.MemberPoints);
        Cart.Message = $"Đã thanh toán đơn {vm.Result.OrderCode}."
            + (vm.Result.PointsEarned > 0 ? $" Cộng {vm.Result.PointsEarned} điểm cho {vm.Result.MemberName}." : "");
        _session.NewCart();
        await Task.WhenAll(SeatMap.RefreshNowAsync(), Con.LoadAsync());

        new ReceiptWindow(vm.Result) { Owner = Application.Current.MainWindow }.ShowDialog();
    }

    [RelayCommand]
    private async Task OpenPickupAsync(string mode)
    {
        var window = new PickupWindow(_api, Enum.Parse<PickupMode>(mode)) { Owner = Application.Current.MainWindow };
        window.ShowDialog();
        if (mode == nameof(PickupMode.Products)) await Con.LoadAsync();
    }

    // Bán Gift Card: hạch toán riêng, không vào giỏ hàng/đơn bán vé (spec mục 6.3)
    [RelayCommand]
    private void SellGiftCard() =>
        new GiftCardSaleWindow(_api) { Owner = Application.Current.MainWindow }.ShowDialog();

    // Phím Timeline (mục 3.5): xem nhanh các suất sắp chiếu; chọn một suất chỉ mở sơ đồ ghế, không đổi giỏ hàng
    [RelayCommand]
    private async Task OpenTimelineAsync()
    {
        var window = new TimelineWindow(_api) { Owner = Application.Current.MainWindow };
        if (window.ShowDialog() != true || window.Selected is not { } picked) return;
        var day = picked.StartAtLocal.Date;
        if (SelectedDate.Date != day)
        {
            // Đổi ngày mà không kích hoạt tải lại hai lần
#pragma warning disable MVVMTK0034
            selectedDate = day;
#pragma warning restore MVVMTK0034
            OnPropertyChanged(nameof(SelectedDate));
            await LoadAsync();
        }
        SelectedShowtime = Showtimes.FirstOrDefault(s => s.Id == picked.Id) ?? SelectedShowtime;
    }

    [RelayCommand]
    private async Task OpenCashDrawerAsync()
    {
        var reason = Microsoft.VisualBasic.Interaction.InputBox("Nhập lý do mở két (tối đa 500 ký tự).", "Mở két thủ công").Trim();
        if (reason.Length == 0) return;
        try
        {
            await _api.OpenCashDrawerAsync(reason);
            MessageBox.Show("Đã mở két mô phỏng và ghi nhật ký.", "Mở két thủ công");
        }
        catch (ApiException ex) { MessageBox.Show(ex.Message, "Mở két thủ công"); }
        catch (HttpRequestException) { MessageBox.Show("Không kết nối được API.", "Mở két thủ công"); }
        catch (TaskCanceledException) { MessageBox.Show("Chưa nhận được xác nhận từ API.", "Mở két thủ công"); }
    }

    // Phím Member: tra cứu hoặc tạo nhanh thành viên rồi gắn vào đơn
    [RelayCommand]
    private void OpenMember()
    {
        var vm = new MemberViewModel(_api);
        var dlg = new MemberWindow(vm) { Owner = Application.Current.MainWindow };
        if (dlg.ShowDialog() == true && vm.Selected is not null)
        {
            Cart.Member = vm.Selected;
            Cart.Message = $"Đã gắn thành viên {vm.Selected.FullName}.";
        }
    }

    // Rời màn hình (đăng xuất) → dừng tự tải lại sơ đồ ghế
    public void Dispose() => SeatMap.Stop();
}
