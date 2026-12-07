using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Customer.Services;

public sealed class CustomerApiException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>Kết quả gọi API: có thể vừa có dữ liệu vừa báo lỗi (vd. giữ ghế thất bại vẫn trả sơ đồ ghế mới nhất).</summary>
public sealed record ApiResult<T>(bool Ok, HttpStatusCode Status, T? Value, string? Message);

/// <summary>
/// Gọi CinemaPOS.Api cho app khách. Dùng chung cookie phiên khách với Cổng web (Path=/khach) nên mọi quy tắc
/// giữ ghế, giá, thanh toán, quyền xem vé và trợ lý AI giống hệt web.
/// - Lệnh ghi gửi kèm antiforgery token (header RequestVerificationToken) lấy từ GET /khach/api/app/phien.
/// - Phiên khách vãng lai hết hạn (15 phút) thì tự mở phiên mới và thử lại một lần; thành viên thì báo cần đăng nhập lại.
/// </summary>
public sealed class CustomerApi
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient http;
    private string token = "";

    public CustomerApi(string baseUrl)
    {
        // AutomaticDecompression: API nén JSON (Brotli/Gzip), nhận về nhỏ hơn nhiều khi đi qua tunnel
        var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true, AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All };
        http = new HttpClient(handler) { BaseAddress = new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/"), Timeout = TimeSpan.FromSeconds(60) };
    }

    public CustomerSessionDto? Session { get; private set; }
    public event Action? SessionChanged;
    /// <summary>Phiên thành viên hết hạn: giao diện mời đăng nhập lại.</summary>
    public event Action? MemberSessionExpired;

    public string Absolute(string path) => new Uri(http.BaseAddress!, path.TrimStart('/')).ToString();

    // ===== Phiên =====

    public async Task<CustomerSessionDto> RefreshSessionAsync()
    {
        using var response = await http.GetAsync("khach/api/app/phien");
        await EnsureOkAsync(response);
        Session = (await response.Content.ReadFromJsonAsync<CustomerSessionDto>(Json))!;
        token = Session.Token;
        SessionChanged?.Invoke();
        return Session;
    }

    /// <summary>Bảo đảm có phiên (giữ ghế, thanh toán cần giỏ hàng): chưa có thì mở phiên khách vãng lai.</summary>
    public async Task EnsureSessionAsync()
    {
        if (Session is not { SignedIn: true }) await RefreshSessionAsync();
        if (Session is { SignedIn: true }) return;
        using (var start = await SendRawAsync(HttpMethod.Post, "khach/api/app/phien/khach", new { })) await EnsureOkAsync(start);
        await RefreshSessionAsync();
    }

    public Task<ApiResult<AppMessageDto>> LoginAsync(string code, string password) =>
        PostAsync<AppMessageDto>("khach/api/app/phien/dang-nhap", new AppLoginRequest(code, password), refreshAfter: true);

    public Task<ApiResult<AppMessageDto>> RegisterAsync(AppRegisterRequest input) =>
        PostAsync<AppMessageDto>("khach/api/app/phien/dang-ky", input, refreshAfter: true);

    public Task<ApiResult<AppOtpSentDto>> RequestOtpAsync(string phone) =>
        PostAsync<AppOtpSentDto>("khach/api/app/phien/quen-mat-khau/otp", new AppOtpRequest(phone));

    public Task<ApiResult<AppMessageDto>> ResetPasswordAsync(AppResetPasswordRequest input) =>
        PostAsync<AppMessageDto>("khach/api/app/phien/quen-mat-khau", input);

    public Task<ApiResult<AppMessageDto>> ChangePasswordAsync(AppChangePasswordRequest input) =>
        PostAsync<AppMessageDto>("khach/api/app/phien/doi-mat-khau", input);

    public Task<AppMemberProfileDto> MemberProfileAsync() => GetAsync<AppMemberProfileDto>("khach/api/app/phien/ho-so");

    public Task<ApiResult<AppMessageDto>> LogoutAsync() =>
        PostAsync<AppMessageDto>("khach/api/app/phien/dang-xuat", new { }, refreshAfter: true);

    // ===== Phim, lịch chiếu =====

    /// <summary>Danh sách phim vừa tải được dùng lại trong 30 giây: quay lại trang chủ hay mở Lịch chiếu không phải chờ máy chủ.</summary>
    private readonly Dictionary<string, (DateTime At, List<AppMovieDto> Movies)> movieCache = [];
    private static readonly TimeSpan MovieCacheTime = TimeSpan.FromSeconds(30);

    public async Task<List<AppMovieDto>> MoviesAsync(string status, string? query)
    {
        var path = $"khach/api/app/phim?status={status}" + (string.IsNullOrWhiteSpace(query) ? "" : "&q=" + Uri.EscapeDataString(query));
        if (movieCache.TryGetValue(path, out var hit) && DateTime.UtcNow - hit.At < MovieCacheTime) return hit.Movies;
        var movies = await GetAsync<List<AppMovieDto>>(path);
        movieCache[path] = (DateTime.UtcNow, movies);
        return movies;
    }

    public Task<AppMovieDetailDto> MovieAsync(int id, DateOnly? date) =>
        GetAsync<AppMovieDetailDto>($"khach/api/app/phim/{id}" + (date is { } d ? $"?date={d:yyyy-MM-dd}" : ""));

    public Task<ApiResult<AppMessageDto>> ReviewAsync(int movieId, int rating, string content) =>
        PostAsync<AppMessageDto>($"khach/api/app/phim/{movieId}/danh-gia", new AppReviewRequest(rating, content));

    public Task<List<AppCinemaDto>> CinemasAsync() => GetAsync<List<AppCinemaDto>>("khach/api/app/rap");

    public Task<List<AppScreeningDto>> ScheduleAsync(DateOnly date, int? cinemaId) =>
        GetAsync<List<AppScreeningDto>>($"khach/api/app/lich?date={date:yyyy-MM-dd}"
            + (cinemaId is int id ? $"&cinemaId={id}" : ""));

    // ===== Ghế, thanh toán, vé =====

    public async Task<AppSeatMapDto> SeatsAsync(int showtimeId)
    {
        await EnsureSessionAsync();
        return await GetAsync<AppSeatMapDto>($"khach/api/app/suat/{showtimeId}/ghe");
    }

    public Task<ApiResult<AppSeatMapDto>> HoldAsync(int showtimeId, List<int> seatIds) =>
        PostAsync<AppSeatMapDto>($"khach/api/app/suat/{showtimeId}/giu", new AppSeatsRequest(seatIds));

    public Task<ApiResult<AppSeatMapDto>> ReleaseAsync(int showtimeId, List<int> seatIds) =>
        PostAsync<AppSeatMapDto>($"khach/api/app/suat/{showtimeId}/bo", new AppSeatsRequest(seatIds));

    public Task<ApiResult<AppSeatMapDto>> TicketTypeAsync(int showtimeId, int seatId, string code) =>
        PostAsync<AppSeatMapDto>($"khach/api/app/suat/{showtimeId}/loai-ve", new AppTicketTypeRequest(seatId, code));

    public Task<ApiResult<AppQuoteDto>> QuoteAsync(AppQuoteRequest input) => PostAsync<AppQuoteDto>("khach/api/app/thanh-toan/bao-gia", input);

    /// <summary>Báo giá cho đơn nháp: đơn đã thanh toán trước đó thì API trả biên nhận thay vì báo giá.</summary>
    public async Task<(AppQuoteDto? Quote, AppReceiptDto? Receipt, string? Error)> QuoteDraftAsync(int showtimeId, Guid draft)
    {
        using var response = await SendAsync(HttpMethod.Post, "khach/api/app/thanh-toan/bao-gia", new AppQuoteRequest(showtimeId, null, null, null, draft));
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Conflict) return (null, null, MessageOf(text) ?? "Không mở được đơn nháp.");
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.TryGetProperty("bookingCode", out _)
            ? (null, doc.RootElement.Deserialize<AppReceiptDto>(Json), null)
            : (doc.RootElement.Deserialize<AppQuoteDto>(Json), null, null);
    }

    public Task<ApiResult<AppReceiptDto>> ConfirmAsync(int showtimeId, string quoteToken) =>
        PostAsync<AppReceiptDto>("khach/api/app/thanh-toan/xac-nhan", new AppConfirmRequest(showtimeId, quoteToken));

    public async Task<AppTransactionHistoryDto> TransactionsAsync()
    {
        await EnsureSessionAsync();
        return await GetAsync<AppTransactionHistoryDto>("khach/api/app/giao-dich");
    }

    public Task<AppReceiptDto> TransactionAsync(int orderId) => GetAsync<AppReceiptDto>($"khach/api/app/giao-dich/{orderId}");

    public Task<AppReceiptDto> BookingAsync(int orderId, int showtimeId) =>
        GetAsync<AppReceiptDto>($"khach/api/app/ve/{orderId}?showtimeId={showtimeId}");

    // ===== Trợ lý AI (dùng lại API của widget web /khach/api/tro-ly) =====

    public async Task<(List<ChatMessageView> Messages, List<ChatActionView> Starters)> ChatHistoryAsync()
    {
        using var response = await http.GetAsync("khach/api/tro-ly");
        await EnsureOkAsync(response);
        var history = (await response.Content.ReadFromJsonAsync<ChatHistory>(Json))!;
        return (history.Messages ?? [], history.Starters ?? []);
    }

    public async Task ChatResetAsync()
    {
        using var response = await SendAsync(HttpMethod.Post, "khach/api/tro-ly/moi", new { });
        await EnsureOkAsync(response);
    }

    /// <summary>Gửi tin nhắn và đọc dần từng dòng NDJSON: trạng thái từng bước, cuối cùng là tin nhắn hoàn chỉnh.</summary>
    public async Task<ChatMessageView?> ChatSendAsync(string question, Action<string> status,
        Action<string, List<ChatBlockView>>? cards = null, CancellationToken ct = default)
    {
        await EnsureSessionAsync();
        for (int attempt = 0; ; attempt++)
        {
            using var request = Request(HttpMethod.Post, "khach/api/tro-ly/tin-nhan", new { question });
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (attempt == 0 && await NeedsRetryAsync(response)) continue;
            if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new CustomerApiException("Bạn đang gửi hơi nhanh. Hãy thử lại sau một phút.");
            await EnsureOkAsync(response);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
            while (await reader.ReadLineAsync(ct) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var item = JsonSerializer.Deserialize<ChatStreamLine>(line, Json);
                switch (item?.Type)
                {
                    case "status": status(item.Text ?? "Đang xử lý…"); break;
                    case "step": status("Đang kiểm tra bước tiếp theo…"); break;
                    case "cards" when item.Blocks is { Count: > 0 } blocks: cards?.Invoke(item.Text ?? "", blocks); status("Đang soạn lời tư vấn…"); break;
                    case "message": return item.Message;
                    case "error": throw new CustomerApiException(item.Text ?? "Trợ lý chưa trả lời được.");
                }
            }
            throw new CustomerApiException("Mất kết nối với trợ lý. Bạn thử lại nhé.");
        }
    }

    // ===== Hạ tầng =====

    private HttpRequestMessage Request(HttpMethod method, string path, object? body)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body, options: Json);
        if (method != HttpMethod.Get) request.Headers.Add("RequestVerificationToken", token);
        return request;
    }

    private async Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string path, object? body)
    {
        using var request = Request(method, path, body);
        return await http.SendAsync(request);
    }

    /// <summary>
    /// 400 do antiforgery (token gắn với phiên cũ) → lấy token mới; 401 khi là khách vãng lai → mở phiên mới.
    /// Cả hai chỉ thử lại một lần.
    /// </summary>
    private async Task<bool> NeedsRetryAsync(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.BadRequest && response.Content.Headers.ContentType?.MediaType is "application/problem+json" or null)
        {
            await RefreshSessionAsync();
            return true;
        }
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            bool wasMember = Session?.IsMember == true;
            await RefreshSessionAsync();
            if (wasMember) { MemberSessionExpired?.Invoke(); return false; }
            await EnsureSessionAsync();
            return true;
        }
        return false;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body)
    {
        var response = await SendRawAsync(method, path, body);
        if (!await NeedsRetryAsync(response)) return response;
        response.Dispose();
        return await SendRawAsync(method, path, body);
    }

    private async Task<T> GetAsync<T>(string path)
    {
        var response = await http.GetAsync(path);
        if (response.StatusCode == HttpStatusCode.Unauthorized && await NeedsRetryAsync(response))
        {
            response.Dispose();
            response = await http.GetAsync(path);
        }
        using (response)
        {
            await EnsureOkAsync(response);
            return (await response.Content.ReadFromJsonAsync<T>(Json))!;
        }
    }

    private async Task<ApiResult<T>> PostAsync<T>(string path, object body, bool refreshAfter = false)
    {
        using var response = await SendAsync(HttpMethod.Post, path, body);
        var text = await response.Content.ReadAsStringAsync();
        if (refreshAfter) await RefreshSessionAsync();   // đăng nhập/đăng xuất đổi danh tính → token mới
        T? value = default;
        string? message = MessageOf(text);
        if (response.Content.Headers.ContentType?.MediaType == "application/json" && text.Length > 0)
            try { value = JsonSerializer.Deserialize<T>(text, Json); } catch (JsonException) { }
        if (response.StatusCode == HttpStatusCode.TooManyRequests) message = "Thao tác quá nhanh, vui lòng thử lại sau ít phút.";
        return new(response.IsSuccessStatusCode, response.StatusCode, value, message);
    }

    private static string? MessageOf(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text[0] != '{') return null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static async Task EnsureOkAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        var message = MessageOf(await response.Content.ReadAsStringAsync()) ?? response.StatusCode switch
        {
            HttpStatusCode.NotFound => "Không tìm thấy dữ liệu (suất chiếu có thể đã ngừng bán).",
            HttpStatusCode.Unauthorized => "Phiên đã hết hạn. Vui lòng thử lại.",
            HttpStatusCode.TooManyRequests => "Thao tác quá nhanh, vui lòng thử lại sau ít phút.",
            _ => $"Máy chủ báo lỗi ({(int)response.StatusCode}).",
        };
        throw new CustomerApiException(message, response.StatusCode);
    }

    private sealed record ChatHistory(bool SignedIn, List<ChatMessageView>? Messages, List<ChatActionView>? Starters);
    private sealed record ChatStreamLine(string? Type, string? Text, ChatMessageView? Message, List<ChatBlockView>? Blocks);
}

// Dữ liệu tin nhắn trợ lý (giống ChatUi phía server)
public sealed record ChatActionView(string Label, string Kind, string Value);
public sealed record ChatCardView(string Title, string? Subtitle, string? Image, string? Text, List<string>? Lines, string? Highlight, List<ChatActionView>? Actions);
public sealed record ChatBlockView(string Type, List<ChatCardView> Cards, string? Title);
public sealed record ChatProgressView(string? Movie, string? Showtime, int? Tickets, string? Seats, string? Total, string Step);
public sealed record ChatMessageView(long Id, string Question, string Text, List<ChatBlockView>? Blocks, List<ChatActionView>? Actions, ChatProgressView? Progress);
