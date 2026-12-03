using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

// Giao diện Quản lý rạp (mục 4 spec): Dashboard · Suất chiếu · Máy POS
public partial class ManagerViewModel : ObservableObject, IDisposable
{
    private readonly ApiClient _api;
    private readonly DispatcherTimer _timer;

    public ManagerViewModel(ApiClient api)
    {
        Analyst = new(api);
        _api = api;
        // Tự làm mới dashboard và trạng thái máy POS mỗi 10 giây
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _timer.Tick += async (_, _) => { await LoadDashboardAsync(); await LoadTerminalsAsync(); };
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(LoadDashboardAsync(), LoadTerminalsAsync(), LoadFormDataAsync());
        await LoadShowtimesAsync();
        await Task.WhenAll(LoadStaffCatalogAsync(), LoadProductCatalogAsync(), LoadPriceCatalogAsync());
        await LoadRefundsAsync();
        await LoadReviewsAsync();
        _timer.Start();
    }

    public void Dispose() => _timer.Stop();
    public AnalystViewModel Analyst { get; }

    [ObservableProperty] private List<RefundRow> refundRows = [];
    [ObservableProperty] private RefundRow? selectedRefund;

    [RelayCommand]
    private Task LoadRefundsAsync() => TryAsync(async () => RefundRows = await _api.GetRefundsAsync());

    [RelayCommand]
    private async Task DecideRefundAsync(string decision)
    {
        if (SelectedRefund is not { Status: "Pending" } row) { Show("Chọn yêu cầu đang chờ duyệt.", true); return; }
        bool approve = decision == "Approve";
        string action = approve ? "Duyệt" : "Từ chối";
        if (MessageBox.Show($"{action} hoàn {row.Amount:N0} đ cho đơn {row.OrderCode}?", "Hoàn tiền",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (await TryAsync(() => _api.DecideRefundAsync(row.Id, approve)))
            Show(approve ? "Đã ghi nhận giao dịch hoàn." : "Đã từ chối yêu cầu.");
        await LoadRefundsAsync();
        await LoadDashboardAsync();
    }

    [ObservableProperty] private List<ReviewRow> reviewRows = [];
    [ObservableProperty] private ReviewRow? selectedReview;

    [RelayCommand]
    private Task LoadReviewsAsync() => TryAsync(async () => ReviewRows = await _api.GetReviewsAsync());

    [RelayCommand]
    private async Task DecideReviewAsync(string action)
    {
        if (SelectedReview is not { } row) { Show("Chọn đánh giá trước.", true); return; }
        if (await TryAsync(() => _api.DecideReviewAsync(row.Id, new(action != "Hide", action == "Spoiler" || (action == "Hide" && row.IsSpoiler)))))
        {
            Show("Đã cập nhật đánh giá.");
            await LoadReviewsAsync();
        }
    }

    [RelayCommand]
    private async Task RefreshSummaryAsync()
    {
        if (SelectedReview is not { } row) { Show("Chọn một đánh giá của phim.", true); return; }
        if (await TryAsync(() => _api.RefreshSummaryAsync(row.MovieId))) Show("Đã cập nhật tóm tắt phim.");
    }

    [ObservableProperty] private string? message;
    [ObservableProperty] private bool messageIsError;
    private void Show(string msg, bool err = false) { Message = msg; MessageIsError = err; }

    private async Task<bool> TryAsync(Func<Task> action)
    {
        try { await action(); return true; }
        catch (ApiException ex) { Show(ex.Message, true); }
        catch (HttpRequestException) { Show("Không kết nối được API.", true); }
        catch (TaskCanceledException) { Show("API phản hồi quá lâu.", true); }
        return false;
    }

    // ===================== MGR-01 Dashboard =====================
    [ObservableProperty] private DateTime dashboardDate = BusinessDay.Today;   // không dùng DateTime.Today
    [ObservableProperty] private CinemaDashboardDto? dashboard;

    partial void OnDashboardDateChanged(DateTime value) => _ = LoadDashboardAsync();

    [RelayCommand]
    private Task LoadDashboardAsync() => TryAsync(async () => Dashboard = await _api.GetDashboardAsync(DashboardDate));

    // ===================== MGR-05 Máy POS =====================
    public ObservableCollection<TerminalDto> Terminals { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LockCommand), nameof(UnlockCommand), nameof(RemoteLogoutCommand),
        nameof(ToggleOrdersCommand), nameof(SendNoticeCommand))]
    private TerminalDto? selectedTerminal;

    [ObservableProperty] private string noticeMessage = "";

    [RelayCommand]
    private Task LoadTerminalsAsync() => TryAsync(async () =>
    {
        var keep = SelectedTerminal?.Id;
        var list = await _api.GetTerminalsAsync();
        Terminals.Clear();
        foreach (var t in list) Terminals.Add(t);
        SelectedTerminal = Terminals.FirstOrDefault(t => t.Id == keep);
    });

    private bool HasTerminal() => SelectedTerminal is not null;

    // TC-13: khóa máy POS từ dashboard rạp
    [RelayCommand(CanExecute = nameof(HasTerminal))]
    private async Task LockAsync()
    {
        var t = SelectedTerminal!;
        if (MessageBox.Show($"Khóa máy {t.Code}? Máy sẽ bị chặn giao dịch mới và tự đăng xuất.", "Khóa máy POS",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (await TryAsync(() => _api.LockTerminalAsync(t.Id))) Show($"Đã khóa {t.Code}.");
        await LoadTerminalsAsync();
        await LoadDashboardAsync();
    }

    [RelayCommand(CanExecute = nameof(HasTerminal))]
    private async Task UnlockAsync()
    {
        var t = SelectedTerminal!;
        if (await TryAsync(() => _api.UnlockTerminalAsync(t.Id))) Show($"Đã mở khóa {t.Code}.");
        await LoadTerminalsAsync();
        await LoadDashboardAsync();
    }

    // ===================== MGR-06 Điều khiển từ xa =====================
    [RelayCommand(CanExecute = nameof(HasTerminal))]
    private async Task RemoteLogoutAsync()
    {
        var t = SelectedTerminal!;
        if (MessageBox.Show($"Đăng xuất phiên bán hàng trên {t.Code}{(t.CurrentEmployee is { } e ? $" ({e})" : "")}?\n" +
                "Ghế đang giữ trên máy sẽ được trả lại; nhân viên có thể đăng nhập lại nếu còn quyền.", "Đăng xuất từ xa",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (await TryAsync(() => _api.RemoteLogoutTerminalAsync(t.Id))) Show($"Đã gửi lệnh đăng xuất tới {t.Code}.");
        await LoadTerminalsAsync();
    }

    [RelayCommand(CanExecute = nameof(HasTerminal))]
    private async Task ToggleOrdersAsync()
    {
        var t = SelectedTerminal!;
        bool accept = !t.AcceptingOrders;
        if (await TryAsync(() => _api.SetTerminalAcceptingOrdersAsync(t.Id, accept)))
            Show(accept ? $"{t.Code} nhận đơn mới trở lại." : $"{t.Code} tạm ngưng nhận đơn mới.");
        await LoadTerminalsAsync();
    }

    [RelayCommand(CanExecute = nameof(HasTerminal))]
    private async Task SendNoticeAsync()
    {
        var t = SelectedTerminal!;
        var message = NoticeMessage.Trim();
        if (message.Length == 0) { Show("Nhập nội dung thông báo."); return; }
        if (await TryAsync(() => _api.NotifyTerminalAsync(t.Id, message)))
        {
            NoticeMessage = "";
            Show($"Đã gửi thông báo tới {t.Code}. Máy nhận trong khoảng 10 giây nếu đang Online.");
        }
    }

    [ObservableProperty] private string terminalCode = "";
    [ObservableProperty] private string terminalName = "";
    [ObservableProperty] private string terminalCounter = "";

    [RelayCommand]
    private async Task RegisterTerminalAsync()
    {
        var request = new RegisterTerminalRequest(TerminalCode, TerminalName, TerminalCounter);
        if (!await TryAsync(() => _api.RegisterTerminalAsync(request))) return;
        TerminalCode = TerminalName = TerminalCounter = "";
        Show("Đã đăng ký máy POS.");
        await LoadTerminalsAsync();
        await LoadDashboardAsync();
    }

    public ObservableCollection<TerminalStaffDto> TerminalStaff { get; } = new();
    public ObservableCollection<TerminalGrantDto> TerminalGrants { get; } = new();
    [ObservableProperty] private TerminalStaffDto? selectedTerminalStaff;
    [ObservableProperty] private TerminalGrantDto? selectedGrant;
    [ObservableProperty] private string employeeCodes = "";
    [ObservableProperty] private bool grantAsShift;
    [ObservableProperty] private string grantFrom = FormatGrantTime(DateTime.UtcNow.AddHours(7));
    [ObservableProperty] private string grantTo = FormatGrantTime(DateTime.UtcNow.AddHours(15));
    [ObservableProperty] private string grantListTitle = "Chọn máy và tải danh sách quyền.";
    private int? listedTerminalId;

    private static string FormatGrantTime(DateTime value) =>
        value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    [RelayCommand]
    private void AddTerminalEmployee()
    {
        if (SelectedTerminalStaff is not { } employee) return;
        EmployeeCodes = GrantAsShift && !string.IsNullOrWhiteSpace(EmployeeCodes)
            ? $"{EmployeeCodes}, {employee.Code}" : employee.Code;
    }

    [RelayCommand]
    private async Task LoadTerminalAccessAsync()
    {
        if (SelectedTerminal is not { } terminal) { Show("Chọn máy POS.", true); return; }
        await TryAsync(async () =>
        {
            var staff = await _api.GetTerminalStaffAsync();
            TerminalStaff.Clear();
            foreach (var employee in staff) TerminalStaff.Add(employee);
            await LoadGrantRowsAsync(terminal);
        });
    }

    private async Task LoadGrantRowsAsync(TerminalDto terminal)
    {
        var grants = await _api.GetTerminalGrantsAsync(terminal.Id);
        if (SelectedTerminal?.Id != terminal.Id) return;
        TerminalGrants.Clear();
        foreach (var grant in grants) TerminalGrants.Add(grant);
        listedTerminalId = terminal.Id;
        GrantListTitle = $"Quyền sử dụng máy {terminal.Code}";
    }

    [RelayCommand]
    private async Task GrantTerminalAccessAsync()
    {
        if (SelectedTerminal is not { } terminal) { Show("Chọn máy POS.", true); return; }
        if (!DateTime.TryParseExact(GrantFrom, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var from)
            || !DateTime.TryParseExact(GrantTo, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var to) || from.Year < 2000 || to.Year >= 9999 || to <= from)
        {
            Show("Nhập giờ bắt đầu và kết thúc theo mẫu yyyy-MM-dd HH:mm.", true);
            return;
        }
        var offset = TimeSpan.FromHours(7);
        var request = new GrantTerminalAccessRequest(
            EmployeeCodes.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList(),
            new DateTimeOffset(from, offset), new DateTimeOffset(to, offset), GrantAsShift);
        if (!await TryAsync(() => _api.GrantTerminalAccessAsync(terminal.Id, request))) return;
        Show(GrantAsShift ? "Đã cấp quyền theo ca." : "Đã cấp quyền cho nhân viên.");
        await TryAsync(() => LoadGrantRowsAsync(terminal));
    }

    [RelayCommand]
    private Task RevokeTerminalGrantAsync() => RevokeTerminalAccessAsync(entireShift: false);

    [RelayCommand]
    private Task RevokeTerminalShiftAsync() => RevokeTerminalAccessAsync(entireShift: true);

    private async Task RevokeTerminalAccessAsync(bool entireShift)
    {
        if (SelectedTerminal is not { } terminal || listedTerminalId != terminal.Id || SelectedGrant is not { } grant)
        {
            Show("Tải danh sách quyền của máy và chọn một dòng.", true);
            return;
        }
        if (entireShift && grant.ShiftId is null) { Show("Dòng đang chọn là quyền cá nhân.", true); return; }
        var target = entireShift ? "toàn bộ ca đã chọn" : grant.EmployeeCode;
        if (MessageBox.Show($"Thu hồi quyền của {target} trên máy {terminal.Code}?", "Thu hồi quyền POS",
            MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (!await TryAsync(() => entireShift
                ? _api.RevokeTerminalShiftAsync(terminal.Id, grant.ShiftId!.Value)
                : _api.RevokeTerminalGrantAsync(terminal.Id, grant.Id))) return;
        Show("Đã thu hồi quyền sử dụng máy.");
        await TryAsync(() => LoadGrantRowsAsync(terminal));
    }

    // ===================== MGR-03 Suất chiếu =====================
    public ObservableCollection<ManagerShowtimeDto> Showtimes { get; } = new();
    public ObservableCollection<MovieDto> Movies { get; } = new();
    public ObservableCollection<RoomDto> Rooms { get; } = new();

    [ObservableProperty] private DateTime showtimeDate = DateTime.Today;
    [ObservableProperty] private MovieDto? newMovie;
    [ObservableProperty] private RoomDto? newRoom;
    [ObservableProperty] private string newTime = "21:00";
    [ObservableProperty] private DateTime editDate = DateTime.Today;
    [ObservableProperty] private string showtimeFormTitle = "Tạo suất mới";
    private int? editingShowtimeId;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteShowtimeCommand), nameof(EditShowtimeCommand))]
    private ManagerShowtimeDto? selectedShowtime;

    partial void OnShowtimeDateChanged(DateTime value)
    {
        if (editingShowtimeId is null) EditDate = value;
        _ = LoadShowtimesAsync();
    }

    private Task LoadFormDataAsync() => TryAsync(async () =>
    {
        var rooms = await _api.GetRoomsAsync();
        Rooms.Clear(); foreach (var r in rooms) Rooms.Add(r);
        NewRoom = Rooms.FirstOrDefault();
        await ReloadMoviesAsync();
    });

    [RelayCommand]
    private Task LoadShowtimesAsync() => TryAsync(async () =>
    {
        var list = await _api.GetManagerShowtimesAsync(ShowtimeDate);
        Showtimes.Clear();
        foreach (var s in list) Showtimes.Add(s);
    });

    [RelayCommand]
    private async Task SaveShowtimeAsync()
    {
        if (NewMovie is null || NewRoom is null) { Show("Chọn phim và phòng.", true); return; }
        if (!TimeOnly.TryParseExact(NewTime.Trim(), "H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        { Show("Giờ chiếu không hợp lệ, nhập dạng 21:00.", true); return; }

        var start = DateTime.SpecifyKind(EditDate.Date + time.ToTimeSpan(), DateTimeKind.Unspecified);
        var request = new CreateShowtimeRequest(NewMovie.Id, NewRoom.Id, start);
        var id = editingShowtimeId;
        if (!await TryAsync(() => id is int key
                ? _api.UpdateShowtimeAsync(key, request) : _api.CreateShowtimeAsync(request))) return;

        Show(id is null ? "Đã tạo suất chiếu." : "Đã lưu thay đổi suất chiếu.");
        NewShowtime();
        if (ShowtimeDate.Date == start.Date) await LoadShowtimesAsync();
        else ShowtimeDate = start.Date;
    }

    private bool HasShowtime() => SelectedShowtime is not null;

    [RelayCommand(CanExecute = nameof(HasShowtime))]
    private void EditShowtime()
    {
        var item = SelectedShowtime!;
        editingShowtimeId = item.Id;
        ShowtimeFormTitle = $"Sửa suất #{item.Id}";
        NewMovie = Movies.FirstOrDefault(m => m.Id == item.MovieId);
        NewRoom = Rooms.FirstOrDefault(r => r.Id == item.RoomId);
        EditDate = item.StartAtLocal.Date;
        NewTime = item.StartAtLocal.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private void NewShowtime()
    {
        editingShowtimeId = null;
        ShowtimeFormTitle = "Tạo suất mới";
        EditDate = ShowtimeDate;
    }

    [RelayCommand(CanExecute = nameof(HasShowtime))]
    private async Task DeleteShowtimeAsync()
    {
        var s = SelectedShowtime!;
        if (MessageBox.Show($"Xóa suất {s.MovieTitle} {s.StartAtLocal:HH:mm} tại {s.RoomName}?", "Xóa suất chiếu",
                MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        if (await TryAsync(() => _api.DeleteShowtimeAsync(s.Id)))
        {
            if (editingShowtimeId == s.Id) NewShowtime();
            Show("Đã xóa suất chiếu.");
        }
        await LoadShowtimesAsync();
    }

    [ObservableProperty] private MovieDto? selectedMovie;
    [ObservableProperty] private string movieTitle = "";
    [ObservableProperty] private string movieDuration = "";
    [ObservableProperty] private string movieFormat = "2D";
    [ObservableProperty] private string movieRating = "P";
    [ObservableProperty] private string movieGenre = "";
    [ObservableProperty] private string movieDescription = "";

    partial void OnSelectedMovieChanged(MovieDto? value)
    {
        MovieTitle = value?.Title ?? "";
        MovieDuration = value?.DurationMinutes.ToString(CultureInfo.InvariantCulture) ?? "";
        MovieFormat = value?.Format ?? "2D";
        MovieRating = value?.AgeRating ?? "P";
        MovieGenre = value?.Genre ?? "";
        MovieDescription = value?.Description ?? "";
    }

    [RelayCommand]
    private void NewMovieForm()
    {
        SelectedMovie = null;
        OnSelectedMovieChanged(null);
    }

    [RelayCommand]
    private async Task SaveMovieAsync()
    {
        if (!int.TryParse(MovieDuration, out var duration) || duration is < 1 or > 600)
        {
            Show("Nhập thời lượng từ 1 đến 600 phút.", true);
            return;
        }
        var request = new SaveMovieRequest(MovieTitle, duration, MovieFormat, MovieRating, MovieGenre, MovieDescription);
        var id = SelectedMovie?.Id;
        if (!await TryAsync(() => id is int key
            ? _api.UpdateMovieAsync(key, request) : _api.CreateMovieAsync(request))) return;
        Show(id is null ? "Đã thêm phim." : "Đã lưu thông tin phim.");
        if (!await TryAsync(ReloadMoviesAsync)) return;
        await LoadShowtimesAsync();
    }

    private async Task ReloadMoviesAsync()
    {
        var selectedId = SelectedMovie?.Id;
        var formId = NewMovie?.Id;
        var list = await _api.GetMoviesAsync();
        Movies.Clear();
        foreach (var movie in list) Movies.Add(movie);
        SelectedMovie = Movies.FirstOrDefault(m => m.Id == selectedId);
        if (SelectedMovie is null) NewMovieForm();
        NewMovie = Movies.FirstOrDefault(m => m.Id == formId) ?? Movies.FirstOrDefault();
    }
}
