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
        _api = api;
        // Tự làm mới dashboard và trạng thái máy POS mỗi 10 giây
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _timer.Tick += async (_, _) => { await LoadDashboardAsync(); await LoadTerminalsAsync(); };
    }

    public async Task InitializeAsync()
    {
        await Task.WhenAll(LoadDashboardAsync(), LoadTerminalsAsync(), LoadFormDataAsync());
        await LoadShowtimesAsync();
        _timer.Start();
    }

    public void Dispose() => _timer.Stop();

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
    [NotifyCanExecuteChangedFor(nameof(LockCommand), nameof(UnlockCommand))]
    private TerminalDto? selectedTerminal;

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

    // ===================== MGR-03 Suất chiếu =====================
    public ObservableCollection<ManagerShowtimeDto> Showtimes { get; } = new();
    public ObservableCollection<MovieDto> Movies { get; } = new();
    public ObservableCollection<RoomDto> Rooms { get; } = new();

    [ObservableProperty] private DateTime showtimeDate = DateTime.Today;
    [ObservableProperty] private MovieDto? newMovie;
    [ObservableProperty] private RoomDto? newRoom;
    [ObservableProperty] private string newTime = "21:00";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteShowtimeCommand))]
    private ManagerShowtimeDto? selectedShowtime;

    partial void OnShowtimeDateChanged(DateTime value) => _ = LoadShowtimesAsync();

    private Task LoadFormDataAsync() => TryAsync(async () =>
    {
        var movies = await _api.GetMoviesAsync();
        var rooms = await _api.GetRoomsAsync();
        Movies.Clear(); foreach (var m in movies) Movies.Add(m);
        Rooms.Clear(); foreach (var r in rooms) Rooms.Add(r);
        NewMovie = Movies.FirstOrDefault();
        NewRoom = Rooms.FirstOrDefault();
    });

    [RelayCommand]
    private Task LoadShowtimesAsync() => TryAsync(async () =>
    {
        var list = await _api.GetManagerShowtimesAsync(ShowtimeDate);
        Showtimes.Clear();
        foreach (var s in list) Showtimes.Add(s);
    });

    [RelayCommand]
    private async Task CreateShowtimeAsync()
    {
        if (NewMovie is null || NewRoom is null) { Show("Chọn phim và phòng.", true); return; }
        if (!TimeOnly.TryParseExact(NewTime.Trim(), "H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        { Show("Giờ chiếu không hợp lệ, nhập dạng 21:00.", true); return; }

        var start = ShowtimeDate.Date + time.ToTimeSpan();
        if (await TryAsync(() => _api.CreateShowtimeAsync(new CreateShowtimeRequest(NewMovie.Id, NewRoom.Id, start))))
            Show($"Đã tạo suất {NewMovie.Title} {start:HH:mm dd/MM} tại {NewRoom.Name}.");
        await LoadShowtimesAsync();
    }

    private bool HasShowtime() => SelectedShowtime is not null;

    [RelayCommand(CanExecute = nameof(HasShowtime))]
    private async Task DeleteShowtimeAsync()
    {
        var s = SelectedShowtime!;
        if (MessageBox.Show($"Xóa suất {s.MovieTitle} {s.StartAtLocal:HH:mm} tại {s.RoomName}?", "Xóa suất chiếu",
                MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        if (await TryAsync(() => _api.DeleteShowtimeAsync(s.Id))) Show("Đã xóa suất chiếu.");
        await LoadShowtimesAsync();
    }
}
