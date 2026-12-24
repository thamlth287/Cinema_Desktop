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
        var dispatcher = Dispatcher.CurrentDispatcher;
        api.SessionChanged += () => dispatcher.Invoke(UpdateSession);
        api.MemberSessionExpired += () => dispatcher.Invoke(() => ShowError("Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại."));
    }

    public CustomerApi Api { get; }
    public ChatViewModel Chat { get; }

    [ObservableProperty] private PageViewModel? current;
    [ObservableProperty] private string? notice;
    [ObservableProperty] private bool noticeIsError;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isMember;
    [ObservableProperty] private bool logoutLocked;
    [ObservableProperty] private string logoutStatus = "";
    [ObservableProperty] private string customerLabel = "Khách";
    [ObservableProperty] private bool isChatOpen;
    [ObservableProperty] private bool canGoBack;
    /// <summary>Lớp phủ đang mở trong cửa sổ chính (trailer, tài khoản, xác nhận) hoặc null.</summary>
    [ObservableProperty] private OverlayViewModel? overlay;

    /// <summary>Mục menu đang sáng trên thanh điều hướng: "home", "schedule", "tickets" hoặc rỗng.</summary>
    [ObservableProperty] private string section = "home";

    partial void OnCurrentChanged(PageViewModel? value) => Section = value switch
    {
        HomeViewModel or MovieViewModel => "home",
        ScheduleViewModel or SeatsViewModel or CheckoutViewModel => "schedule",
        MemberPageViewModel => "member",
        TicketsViewModel or ReceiptViewModel => "tickets",
        _ => "",
    };

    [RelayCommand]
    public void CloseOverlay()
    {
        if (Overlay is AccountViewModel { Working: true }) return;
        DismissOverlay();
    }

    private void DismissOverlay()
    {
        if (Overlay is AccountViewModel) afterSignIn = null;   // khách đóng khung đăng nhập: bỏ việc đặt vé đang chờ
        Overlay = null;
    }

    public async Task InitializeAsync()
    {
        await RunAsync(async () => await Api.RefreshSessionAsync());
        await NavigateAsync(new HomeViewModel(this), push: false);
    }

    private CancellationTokenSource session = new();
    internal CancellationToken SessionToken => session.Token;

    private void ResetSession()
    {
        reconnectAt = null;
        var previous = session;
        session = new();
        previous.Cancel();
        previous.Dispose();
        Chat.Clear();
    }

    private void UpdateSession()
    {
        var memberSessionEnded = IsMember && Api.Session?.IsMember != true;
        IsMember = Api.Session?.IsMember == true;
        CustomerLabel = IsMember ? Api.Session?.Name ?? "Thành viên" : "Khách vãng lai";
        if (memberSessionEnded)
        {
            IsChatOpen = false;
            ResetSession();
            DismissOverlay();
            Notice = null;
            history.Clear();
            CanGoBack = false;
        }
        if (!LogoutLocked && (memberSessionEnded || (!IsMember && Current is SeatsViewModel or CheckoutViewModel)))
        {
            history.Clear();
            _ = NavigateAsync(new HomeViewModel(this), push: false);
        }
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

    public Task OpenMovieAsync(int id, DateOnly? date = null, bool focusSchedule = false) => NavigateAsync(new MovieViewModel(this, id, date, focusSchedule));
    // Đặt vé (chọn ghế, thanh toán) chỉ dành cho thành viên đã đăng nhập: khách vãng lai được mời đăng nhập/đăng ký trước,
    // đăng nhập xong thì đi tiếp đúng màn hình đang định mở.
    public Task OpenSeatsAsync(int showtimeId, int groupSize = 2, ProductDto? combo = null) =>
        RequireMemberAsync(() => NavigateAsync(new SeatsViewModel(this, showtimeId) { GroupSize = groupSize, QuickCombo = combo }));
    public Task OpenCheckoutAsync(int showtimeId, Guid? draft = null, ProductDto? combo = null) =>
        RequireMemberAsync(() => NavigateAsync(new CheckoutViewModel(this, showtimeId, draft, combo)));
    public Task OpenReceiptAsync(AppReceiptDto receipt, bool push = true) =>
        NavigateAsync(new ReceiptViewModel(this, receipt), push);

    internal Task LoadReceiptAsync(int orderId, int? showtimeId = null) => RunAsync(async () =>
    {
        var ct = SessionToken;
        var source = Current;
        try
        {
            var receipt = showtimeId is int id ? await Api.BookingAsync(orderId, id, ct)
                : await Api.TransactionAsync(orderId, ct);
            if (!ct.IsCancellationRequested && Current == source && !LogoutLocked)
                await OpenReceiptAsync(receipt);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    });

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
            await LoadReceiptAsync(int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value));
        else if ((m = Regex.Match(path, @"^/khach/(\d+)")).Success) await OpenMovieAsync(int.Parse(m.Groups[1].Value));
        else if (path.StartsWith("/khach/xem/ve", StringComparison.Ordinal)) await TicketsAsync();
        else if (path is "/khach" or "/khach/") await HomeAsync();
    }

    // ===== Tài khoản =====

    /// <summary>Việc cần làm tiếp sau khi khách đăng nhập thành công (vd. mở sơ đồ ghế của suất vừa chọn).</summary>
    private Func<Task>? afterSignIn;

    [RelayCommand] private void Account() { afterSignIn = null; Overlay = new AccountViewModel(this); }
    [RelayCommand] private void ChangePassword() => Overlay = new ChangePasswordViewModel(this);

    [RelayCommand]
    private Task MemberProfileAsync() => RunAsync(async () =>
    {
        var ct = SessionToken;
        var profile = await Api.MemberProfileAsync();
        if (!ct.IsCancellationRequested && IsMember) Overlay = new MemberProfileViewModel(this, profile);
    });

    private Task RequireMemberAsync(Func<Task> next)
    {
        if (IsMember) return next();
        afterSignIn = next;
        Overlay = new AccountViewModel(this) { Error = "Vui lòng đăng nhập hoặc đăng ký thành viên để đặt vé." };
        return Task.CompletedTask;
    }

    /// <summary>Đăng nhập/đăng ký thành công: đóng lớp phủ, tải lại màn hình đang xem theo tài khoản mới.</summary>
    public async Task SignedInAsync(string message)
    {
        var next = afterSignIn;
        DismissOverlay();
        ResetSession();
        var ct = SessionToken;
        if (IsChatOpen) await Chat.OpenAsync();
        if (ct.IsCancellationRequested) return;
        ShowInfo(message);
        if (IsMember && Api.HasPendingPayments())
        {
            var history = await Api.TransactionsAsync();
            if (ct.IsCancellationRequested) return;
            var paid = history.Transactions.FirstOrDefault(t => Api.HasPendingPayment(t.RecoveryId));
            if (paid is not null)
            {
                var receipt = await Api.TransactionAsync(paid.OrderId, ct);
                if (ct.IsCancellationRequested) return;
                await OpenReceiptAsync(receipt);
                Api.ClearPendingPayment(paid.RecoveryId);
                ShowInfo("Đã tìm thấy giao dịch trước đó. Hãy kiểm tra biên nhận trước khi đặt thêm vé.");
                return;
            }
        }
        if (next is not null) await next();
        else if (Current is not null) await RunAsync(Current.LoadAsync);
    }

    [ObservableProperty] private bool idleWarning;

    public void CheckIdle(TimeSpan elapsed)
    {
        var active = !LogoutLocked && (Api.Session?.SignedIn == true || Overlay is AccountViewModel
            || IsChatOpen || Chat.Input.Length > 0 || Chat.Turns.Count > 0);
        IdleWarning = active && elapsed >= TimeSpan.FromSeconds(270);
        if (!active || elapsed < TimeSpan.FromMinutes(5)) return;
        IdleWarning = false;
        RetryLogoutCommand.Execute(null);
    }

    [RelayCommand]
    private void Logout() => Overlay = new ConfirmViewModel(this, "Đăng xuất? Ghế bạn đang giữ sẽ được giải phóng.", "Đăng xuất", () => RetryLogoutCommand.ExecuteAsync(null));

    [RelayCommand]
    private async Task RetryLogoutAsync()
    {
        LogoutLocked = true;
        DismissOverlay();
        afterSignIn = null;
        LogoutStatus = "Đang đăng xuất…";
        IsChatOpen = false;
        ResetSession();
        Current?.Leave();
        Current = null;
        history.Clear();
        CanGoBack = false;
        Notice = null;
        try
        {
            var result = await Api.LogoutAsync();
            if (!result.Ok || Api.Session is not { SignedIn: false })
            {
                LogoutStatus = "Chưa xác nhận được đăng xuất. Vui lòng thử lại.";
                return;
            }
        }
        catch (Exception ex) when (ex is CustomerApiException or HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            LogoutStatus = "Chưa xác nhận được đăng xuất. Kiểm tra kết nối và thử lại.";
            return;
        }
        LogoutLocked = false;
        ShowInfo("Đã đăng xuất.");
        await NavigateAsync(new HomeViewModel(this), push: false);
    }

    // ===== Trợ lý AI =====

    [RelayCommand]
    private async Task ToggleChatAsync()
    {
        if (IsChatOpen) IsChatOpen = false;
        else if (await Chat.OpenAsync()) IsChatOpen = true;
    }

    public async Task AskAssistantAsync(string question)
    {
        if (!await Chat.OpenAsync()) return;
        IsChatOpen = true;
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

    private DateTime? reconnectAt;
    public async Task ReconnectIfNeededAsync()
    {
        if (reconnectAt is not { } due || DateTime.UtcNow < due || LogoutLocked || IsBusy) return;
        reconnectAt = null;
        var page = Current;
        var ct = SessionToken;
        await RunAsync(async () =>
        {
            await Api.RefreshSessionAsync(ct);
            if (ct.IsCancellationRequested || Current != page) return;
            // Chỉ tự tải lại trang đọc dữ liệu, không gửi lại lệnh giữ ghế hay thanh toán.
            if (page is HomeViewModel or ScheduleViewModel or MovieViewModel or SeatsViewModel or TicketsViewModel)
                await page.LoadAsync();
            if (!ct.IsCancellationRequested) ShowInfo("Đã kết nối lại với máy chủ.");
        });
    }

    private int activeRequests;

    public async Task RunAsync(Func<Task> action)
    {
        activeRequests++;
        IsBusy = true;
        try { await action(); }
        catch (Exception ex) when (ex is CustomerApiException or HttpRequestException or OperationCanceledException
            or System.IO.IOException or System.Text.Json.JsonException)
        {
            if (ex is HttpRequestException or TaskCanceledException or System.IO.IOException)
                reconnectAt = DateTime.UtcNow.AddSeconds(10);
            ShowError(Describe(ex));
        }
        finally { IsBusy = --activeRequests > 0; }
    }

    [RelayCommand] private void CloseNotice() => Notice = null;
}
