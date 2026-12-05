using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Desktop.Services;

// Lỗi nghiệp vụ API trả về (sai mật khẩu, máy bị khóa...)
public class ApiException(string message, HttpStatusCode status) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

// Mọi lời gọi API của app WPF đi qua lớp này
public class ApiClient
{
    private readonly HttpClient _http;

    // Bắn ra khi token hết hạn/không hợp lệ để quay về màn đăng nhập
    public event Action? SessionExpired;
    // Bắn ra khi API báo máy POS đã bị khóa (423)
    public event Action<string>? TerminalLocked;

    public ApiClient(PosSettings settings)
    {
        _http = new HttpClient
        {
            BaseAddress = new Uri(settings.ApiBaseUrl),
            Timeout = TimeSpan.FromSeconds(10),
        };
    }

    public void SetToken(string? token) =>
        _http.DefaultRequestHeaders.Authorization =
            token is null ? null : new AuthenticationHeaderValue("Bearer", token);

    // ===== Auth =====
    public async Task<LoginResponse> LoginAsync(LoginRequest req)
    {
        var resp = await _http.PostAsJsonAsync("api/auth/login", req);
        await EnsureOkAsync(resp, isLogin: true);
        return (await resp.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    // ===== Dữ liệu =====
    public Uri TrailerUri(int movieId) => new(_http.BaseAddress!, $"api/movies/{movieId}/trailer");

    public Task<List<MovieDto>> GetMoviesAsync() =>
        GetAsync<List<MovieDto>>("api/movies");

    // Phím Timeline: các suất sắp chiếu gần nhất (mục 3.5)
    public Task<List<UpcomingShowtimeDto>> GetUpcomingShowtimesAsync(int count = 12) =>
        GetAsync<List<UpcomingShowtimeDto>>($"api/showtimes/upcoming?count={count}");

    public Task<List<ShowtimeDto>> GetShowtimesAsync(DateTime date) =>
        GetAsync<List<ShowtimeDto>>($"api/showtimes?date={date:yyyy-MM-dd}");

    // ===== Giá vé =====
    public Task<PriceListDto> GetPriceListAsync(int showtimeId) =>
        GetAsync<PriceListDto>($"api/showtimes/{showtimeId}/prices");

    // ===== Bắp nước =====
    public Task<List<ProductDto>> GetProductsAsync() =>
        GetAsync<List<ProductDto>>("api/products");

    // ===== Ghế =====
    public Task<SeatMapDto> GetSeatMapAsync(int showtimeId, Guid cartId) =>
        GetAsync<SeatMapDto>($"api/showtimes/{showtimeId}/seats?cartId={cartId}");

    public async Task<HoldResultDto> HoldAsync(HoldRequest req)
    {
        var resp = await _http.PostAsJsonAsync("api/holds", req);
        await EnsureOkAsync(resp, isLogin: false);
        return (await resp.Content.ReadFromJsonAsync<HoldResultDto>())!;
    }

    public async Task ReleaseAsync(HoldRequest req)
    {
        var resp = await _http.PostAsJsonAsync("api/holds/release", req);
        await EnsureOkAsync(resp, isLogin: false);
    }

    public async Task ReleaseCartAsync(Guid cartId)
    {
        var resp = await _http.PostAsJsonAsync("api/holds/release-cart", new ReleaseCartRequest(cartId));
        await EnsureOkAsync(resp, isLogin: false);
    }

    // ===== Thanh toán =====
    public async Task<CheckoutResultDto> CheckoutAsync(CheckoutRequest req)
    {
        var resp = await _http.PostAsJsonAsync("api/orders/checkout", req);
        await EnsureOkAsync(resp, isLogin: false);
        return (await resp.Content.ReadFromJsonAsync<CheckoutResultDto>())!;
    }

    // Tra đơn theo IdempotencyKey; null nếu chưa có đơn
    public async Task<CheckoutResultDto?> FindOrderByKeyAsync(Guid key)
    {
        var resp = await _http.GetAsync($"api/orders/by-key/{key}");
        if (resp.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureOkAsync(resp, isLogin: false);
        return await resp.Content.ReadFromJsonAsync<CheckoutResultDto>();
    }

    // ===== Thành viên & ưu đãi =====
    public Task<List<MemberDto>> SearchMembersAsync(string q) =>
        GetAsync<List<MemberDto>>($"api/members/search?q={Uri.EscapeDataString(q)}");

    public async Task<MemberDto> QuickMemberAsync(QuickMemberRequest req)
    {
        var resp = await _http.PostAsJsonAsync("api/members/quick", req);
        await EnsureOkAsync(resp, isLogin: false);
        return (await resp.Content.ReadFromJsonAsync<MemberDto>())!;
    }

    public async Task<BenefitPreviewDto> PreviewBenefitAsync(BenefitPreviewRequest req)
    {
        var resp = await _http.PostAsJsonAsync("api/benefits/preview", req);
        await EnsureOkAsync(resp, isLogin: false);
        return (await resp.Content.ReadFromJsonAsync<BenefitPreviewDto>())!;
    }

    public async Task<GiftCardSaleResult> SellGiftCardAsync(SellGiftCardRequest req)
    {
        var resp = await _http.PostAsJsonAsync("api/giftcards/sell", req);
        await EnsureOkAsync(resp, isLogin: false);
        return (await resp.Content.ReadFromJsonAsync<GiftCardSaleResult>())!;
    }

    public Task<GiftCardDto> GetGiftCardAsync(string code) =>
        GetAsync<GiftCardDto>($"api/giftcards/{Uri.EscapeDataString(code.Trim())}");

    public Task<PickupDetailsDto> LookupPickupAsync(string code) =>
        GetAsync<PickupDetailsDto>($"api/pickup/lookup?code={Uri.EscapeDataString(code)}");

    public Task CollectTicketsAsync(string bookingCode) =>
        PostAsync($"api/pickup/{Uri.EscapeDataString(bookingCode)}/tickets", null);
    public Task CollectProductsAsync(string bookingCode) =>
        PostAsync($"api/pickup/{Uri.EscapeDataString(bookingCode)}/products", null);
    public Task AuthorizeReprintAsync(string orderCode) =>
        PostAsync($"api/pickup/{Uri.EscapeDataString(orderCode)}/reprint", null);

    // ===== Máy POS =====
    public async Task<HeartbeatResultDto> HeartbeatAsync()
    {
        var resp = await _http.PostAsync("api/terminals/heartbeat", null);
        await EnsureOkAsync(resp, isLogin: false);
        return (await resp.Content.ReadFromJsonAsync<HeartbeatResultDto>())!;
    }

    public async Task LogoutAsync()
    {
        var resp = await _http.PostAsync("api/auth/logout", null);
        await EnsureOkAsync(resp, isLogin: false);
    }

    // ===== Quản lý rạp =====
    public Task<CinemaDashboardDto> GetDashboardAsync(DateTime date) =>
        GetAsync<CinemaDashboardDto>($"api/manage/dashboard?date={date:yyyy-MM-dd}");

    public Task<List<TerminalDto>> GetTerminalsAsync() => GetAsync<List<TerminalDto>>("api/manage/terminals");
    public async Task<AnalystResult> AskAnalystAsync(string question, string? previousQuestion = null, string? previousAnswer = null)
    {
        using var response = await _http.PostAsJsonAsync("api/analyst", new AnalystQuestion(question, previousQuestion, previousAnswer));
        await EnsureOkAsync(response, isLogin: false);
        return (await response.Content.ReadFromJsonAsync<AnalystResult>())!;
    }
    public Task<List<StaffProfile>> GetStaffProfilesAsync() => GetAsync<List<StaffProfile>>("api/manage/catalog/staff");
    public Task SaveStaffAsync(int id, SaveStaffProfile input) => PutAsync($"api/manage/catalog/staff/{id}", input);
    public Task<List<CatalogItem>> GetCatalogItemsAsync() => GetAsync<List<CatalogItem>>("api/manage/catalog/products");
    public Task SaveCatalogItemAsync(int id, SaveCatalogItem input) => PutAsync($"api/manage/catalog/products/{id}", input);
    public Task<List<TicketRate>> GetTicketRatesAsync() => GetAsync<List<TicketRate>>("api/manage/catalog/prices");
    public Task SaveTicketRateAsync(TicketRate input) => PutAsync("api/manage/catalog/prices", input);
    public Task OpenCashDrawerAsync(string reason) => PostAsync("api/terminals/cash-drawer/open", reason);
    public async Task<RefundRequestResult> RequestRefundAsync(RequestRefund input)
    {
        var resp = await _http.PostAsJsonAsync("api/refunds", input);
        await EnsureOkAsync(resp, isLogin: false);
        return (await resp.Content.ReadFromJsonAsync<RefundRequestResult>())!;
    }
    public Task<List<RefundRow>> GetRefundsAsync() => GetAsync<List<RefundRow>>("api/refunds");
    public Task DecideRefundAsync(int id, bool approve) => PostAsync($"api/refunds/{id}/decision", approve);
    public Task<List<ReviewRow>> GetReviewsAsync() => GetAsync<List<ReviewRow>>("api/manage/reviews");
    public Task DecideReviewAsync(int id, ReviewDecision decision) => PostAsync($"api/manage/reviews/{id}", decision);
    public Task RefreshSummaryAsync(int movieId) => PostAsync($"api/manage/reviews/summary/{movieId}", null);

    public Task LockTerminalAsync(int id) => PostAsync($"api/manage/terminals/{id}/lock", null);
    public Task UnlockTerminalAsync(int id) => PostAsync($"api/manage/terminals/{id}/unlock", null);
    // MGR-06: đăng xuất từ xa, bật/tắt nhận đơn mới, gửi thông báo
    public Task RemoteLogoutTerminalAsync(int id) => PostAsync($"api/manage/terminals/{id}/logout", null);
    public Task SetTerminalAcceptingOrdersAsync(int id, bool accepting) =>
        PostAsync($"api/manage/terminals/{id}/orders", new TerminalOrdersRequest(accepting));
    public Task NotifyTerminalAsync(int id, string message) =>
        PostAsync($"api/manage/terminals/{id}/notify", new TerminalNoticeRequest(message));
    public Task RegisterTerminalAsync(RegisterTerminalRequest request) => PostAsync("api/manage/terminals", request);
    public Task<List<TerminalStaffDto>> GetTerminalStaffAsync() => GetAsync<List<TerminalStaffDto>>("api/manage/terminals/staff");
    public Task<List<TerminalGrantDto>> GetTerminalGrantsAsync(int id) =>
        GetAsync<List<TerminalGrantDto>>($"api/manage/terminals/{id}/grants");
    public Task GrantTerminalAccessAsync(int id, GrantTerminalAccessRequest request) =>
        PostAsync($"api/manage/terminals/{id}/grants", request);
    public Task RevokeTerminalGrantAsync(int id, int grantId) =>
        PostAsync($"api/manage/terminals/{id}/grants/{grantId}/revoke", null);
    public Task RevokeTerminalShiftAsync(int id, Guid shiftId) =>
        PostAsync($"api/manage/terminals/{id}/shifts/{shiftId}/revoke", null);

    public Task<List<RoomDto>> GetRoomsAsync() => GetAsync<List<RoomDto>>("api/manage/rooms");

    public Task<List<ManagerShowtimeDto>> GetManagerShowtimesAsync(DateTime date) =>
        GetAsync<List<ManagerShowtimeDto>>($"api/manage/showtimes?date={date:yyyy-MM-dd}");

    public Task CreateShowtimeAsync(CreateShowtimeRequest req) => PostAsync("api/manage/showtimes", req);
    public Task UpdateShowtimeAsync(int id, CreateShowtimeRequest req) => PutAsync($"api/manage/showtimes/{id}", req);
    public Task CreateMovieAsync(SaveMovieRequest req) => PostAsync("api/manage/movies", req);
    public Task UpdateMovieAsync(int id, SaveMovieRequest req) => PutAsync($"api/manage/movies/{id}", req);

    public async Task DeleteShowtimeAsync(int id)
    {
        var resp = await _http.DeleteAsync($"api/manage/showtimes/{id}");
        await EnsureOkAsync(resp, isLogin: false);
    }

    // ===== Quản lý khu vực =====
    public Task<List<RegionReviewStatDto>> GetRegionReviewStatsAsync(DateTime from, DateTime to) =>
        GetAsync<List<RegionReviewStatDto>>($"api/region/reviews?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");

    public Task<RegionOverviewDto> GetRegionOverviewAsync(DateTime from, DateTime to) =>
        GetAsync<RegionOverviewDto>($"api/region/overview?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");

    private async Task PostAsync(string url, object? body)
    {
        var resp = body is null ? await _http.PostAsync(url, null) : await _http.PostAsJsonAsync(url, body);
        await EnsureOkAsync(resp, isLogin: false);
    }

    private async Task PutAsync(string url, object body)
    {
        using var resp = await _http.PutAsJsonAsync(url, body);
        await EnsureOkAsync(resp, isLogin: false);
    }

    // ===== Dùng chung =====
    private async Task<T> GetAsync<T>(string url)
    {
        var resp = await _http.GetAsync(url);
        await EnsureOkAsync(resp, isLogin: false);
        return (await resp.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task EnsureOkAsync(HttpResponseMessage resp, bool isLogin)
    {
        if (resp.IsSuccessStatusCode) return;

        string? message = null;
        try { message = (await resp.Content.ReadFromJsonAsync<ApiError>())?.Message; }
        catch { /* body rỗng hoặc không phải JSON */ }

        if (resp.StatusCode == HttpStatusCode.Unauthorized && !isLogin)
        {
            SessionExpired?.Invoke();
            message ??= "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";
        }

        if (resp.StatusCode == HttpStatusCode.Locked)
        {
            message ??= "Máy POS đã bị khóa.";
            TerminalLocked?.Invoke(message);
        }

        message ??= resp.StatusCode switch
        {
            HttpStatusCode.Forbidden => "Bạn không có quyền thực hiện thao tác này.",
            HttpStatusCode.NotFound => "Không tìm thấy dữ liệu.",
            _ => $"Lỗi máy chủ ({(int)resp.StatusCode}).",
        };
        throw new ApiException(message, resp.StatusCode);
    }
}
