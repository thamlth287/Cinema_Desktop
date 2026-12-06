using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using CinemaPOS.Customer.Services;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Customer.ViewModels;

/// <summary>Trang con có thể tải dữ liệu và dọn dẹp (bộ đếm giờ) khi rời trang.</summary>
public abstract class PageViewModel(MainViewModel main) : ObservableObject
{
    protected MainViewModel Main { get; } = main;
    protected CustomerApi Api => Main.Api;
    public virtual Task LoadAsync() => Task.CompletedTask;
    public virtual void Leave() { }
}

/// <summary>Khung app: điều hướng giữa các trang, phiên khách, thông báo, khung trợ lý AI.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly Stack<PageViewModel> history = new();
    private readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(7) };

    public MainViewModel(CustomerApi api)
    {
        Api = api;
        Chat = new ChatViewModel(this);
        noticeTimer.Tick += (_, _) => { noticeTimer.Stop(); Notice = null; };
        api.SessionChanged += () => Application.Current.Dispatcher.Invoke(UpdateSession);
        api.MemberSessionExpired += () => Application.Current.Dispatcher.Invoke(() => ShowError("Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại."));
    }

    public CustomerApi Api { get; }
    public ChatViewModel Chat { get; }

    [ObservableProperty] private PageViewModel? current;
    [ObservableProperty] private string? notice;
    [ObservableProperty] private bool noticeIsError;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isMember;
    [ObservableProperty] private string customerLabel = "Khách";
    [ObservableProperty] private bool isChatOpen;
    [ObservableProperty] private bool canGoBack;
    /// <summary>Lớp phủ đang mở trong cửa sổ chính (trailer, tài khoản, xác nhận) hoặc null.</summary>
    [ObservableProperty] private OverlayViewModel? overlay;

    [RelayCommand] public void CloseOverlay() => Overlay = null;

    public async Task InitializeAsync()
    {
        await RunAsync(async () => await Api.RefreshSessionAsync());
        await NavigateAsync(new HomeViewModel(this), push: false);
    }

    private void UpdateSession()
    {
        IsMember = Api.Session?.IsMember == true;
        CustomerLabel = IsMember ? Api.Session?.Name ?? "Thành viên" : "Khách vãng lai";
    }

    // ===== Điều hướng =====

    public async Task NavigateAsync(PageViewModel page, bool push = true)
    {
        if (Current is { } old)
        {
            old.Leave();
            if (push) history.Push(old);
        }
        Current = page;
        CanGoBack = history.Count > 0;
        await RunAsync(page.LoadAsync);
    }

    [RelayCommand]
    private async Task BackAsync()
    {
        if (history.Count == 0) return;
        Current?.Leave();
        Current = history.Pop();
        CanGoBack = history.Count > 0;
        await RunAsync(Current.LoadAsync);
    }

    [RelayCommand] private Task HomeAsync() => NavigateAsync(new HomeViewModel(this));
    [RelayCommand] private Task ScheduleAsync() => NavigateAsync(new ScheduleViewModel(this));
    [RelayCommand] private Task TicketsAsync() => NavigateAsync(new TicketsViewModel(this));

    public Task OpenMovieAsync(int id, DateOnly? date = null) => NavigateAsync(new MovieViewModel(this, id, date));
    public Task OpenSeatsAsync(int showtimeId) => NavigateAsync(new SeatsViewModel(this, showtimeId));
    public Task OpenCheckoutAsync(int showtimeId, Guid? draft = null) => NavigateAsync(new CheckoutViewModel(this, showtimeId, draft));
    public Task OpenReceiptAsync(AppReceiptDto receipt) => NavigateAsync(new ReceiptViewModel(this, receipt));

    public void OpenTrailer(int movieId, string title) =>
        Overlay = new TrailerViewModel(this, Api.Absolute($"api/movies/{movieId}/trailer"), title);

    /// <summary>
    /// Liên kết trong câu trả lời của trợ lý (cùng định dạng với web) → mở đúng màn hình của app.
    /// Liên kết không nhận ra thì bỏ qua: app không mở trang ngoài.
    /// </summary>
    public async Task HandleLinkAsync(string path)
    {
        Match m;
        if ((m = Regex.Match(path, @"^/api/movies/(\d+)/trailer")).Success) OpenTrailer(int.Parse(m.Groups[1].Value), "Trailer");
        else if ((m = Regex.Match(path, @"^/khach/ghe/(\d+)")).Success) await OpenSeatsAsync(int.Parse(m.Groups[1].Value));
        else if ((m = Regex.Match(path, @"^/khach/gio/(\d+)\?draft=([0-9a-fA-F-]{36})")).Success)
            await OpenCheckoutAsync(int.Parse(m.Groups[1].Value), Guid.Parse(m.Groups[2].Value));
        else if ((m = Regex.Match(path, @"^/khach/gio/(\d+)\?handler=Booking&orderId=(\d+)")).Success)
            await RunAsync(async () => await OpenReceiptAsync(await Api.BookingAsync(int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value))));
        else if ((m = Regex.Match(path, @"^/khach/(\d+)")).Success) await OpenMovieAsync(int.Parse(m.Groups[1].Value));
        else if (path.StartsWith("/khach/xem/ve", StringComparison.Ordinal)) await TicketsAsync();
        else if (path is "/khach" or "/khach/") await HomeAsync();
    }

    // ===== Tài khoản =====

    [RelayCommand] private void Account() => Overlay = new AccountViewModel(this);

    /// <summary>Đăng nhập/đăng ký thành công: đóng lớp phủ, tải lại màn hình đang xem theo tài khoản mới.</summary>
    public async Task SignedInAsync(string message)
    {
        CloseOverlay();
        Chat.Clear();
        if (IsChatOpen) await Chat.OpenAsync();
        ShowInfo(message);
        if (Current is not null) await RunAsync(Current.LoadAsync);
    }

    [RelayCommand]
    private void Logout() => Overlay = new ConfirmViewModel(this, "Đăng xuất? Ghế bạn đang giữ sẽ được giải phóng.", "Đăng xuất", () => RunAsync(async () =>
        {
            await Api.LogoutAsync();
            Chat.Clear();
            ShowInfo("Đã đăng xuất.");
            history.Clear();
            await NavigateAsync(new HomeViewModel(this), push: false);
        }));

    // ===== Trợ lý AI =====

    [RelayCommand]
    private async Task ToggleChatAsync()
    {
        IsChatOpen = !IsChatOpen;
        if (IsChatOpen) await Chat.OpenAsync();
    }

    public async Task AskAssistantAsync(string question)
    {
        IsChatOpen = true;
        await Chat.OpenAsync();
        await Chat.SendAsync(question);
    }

    /// <summary>Trợ lý vừa giữ/bỏ ghế hoặc lập đơn: làm mới màn hình ghế/thanh toán đang mở để khớp dữ liệu thật.</summary>
    public async Task RefreshAfterAssistantAsync()
    {
        if (Current is SeatsViewModel or CheckoutViewModel or TicketsViewModel) await RunAsync(Current.LoadAsync);
    }

    // ===== Thông báo, lỗi =====

    public void ShowInfo(string message) { NoticeIsError = false; Notice = message; noticeTimer.Stop(); noticeTimer.Start(); }
    public void ShowError(string message) { NoticeIsError = true; Notice = message; noticeTimer.Stop(); noticeTimer.Start(); }

    public static string Describe(Exception ex) => ex switch
    {
        CustomerApiException api => api.Message,
        HttpRequestException => "Không kết nối được máy chủ CinemaHub. Kiểm tra API đang chạy và địa chỉ trong appsettings.json.",
        TaskCanceledException => "Máy chủ phản hồi quá lâu. Vui lòng thử lại.",
        _ => "Đã có lỗi ngoài dự kiến. Vui lòng thử lại.",
    };

    public async Task RunAsync(Func<Task> action)
    {
        IsBusy = true;
        try { await action(); }
        catch (Exception ex) when (ex is CustomerApiException or HttpRequestException or TaskCanceledException) { ShowError(Describe(ex)); }
        finally { IsBusy = false; }
    }

    [RelayCommand] private void CloseNotice() => Notice = null;
}
