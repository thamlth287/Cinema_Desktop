using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace CinemaPOS.Api.Services;

/// <summary>Ba năng lực AI của SRS v3 (mục 6.3). Mỗi năng lực có thể dùng model riêng.</summary>
public enum AiFeature { Chat, Review, Analyst }

/// <summary>
/// AI Orchestration: cổng duy nhất để Backend gọi nhà cung cấp LLM.
/// - Giữ API key ở server, client không bao giờ gọi thẳng LLM.
/// - Model cấu hình theo từng tính năng: Ai:Chat:Model, Ai:Review:Model, Ai:Analyst:Model (mặc định Ai:Model).
/// - Thử lại một lần khi nhà cung cấp quá tải (429/5xx).
/// - Ghi log số token để theo dõi chi phí.
/// Muốn đổi sang OpenAI hoặc LLM cục bộ chỉ cần thay lớp này; logic POS không đổi.
/// </summary>
public sealed class LlmGateway(HttpClient http, IConfiguration config, ILogger<LlmGateway>? log = null)
{
    private const string DefaultModel = "gemini-3.5-flash-lite";

    private string? ApiKey => FirstNonEmpty(config["Ai:ApiKey"], config["BookingChat:ApiKey"], config["GEMINI_API_KEY"]);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

    public string ModelFor(AiFeature feature) =>
        FirstNonEmpty(config[$"Ai:{feature}:Model"], config["Ai:Model"], config["BookingChat:Model"]) ?? DefaultModel;

    /// <summary>
    /// Mức suy nghĩ theo tính năng (Ai:Chat:ThinkingLevel = minimal | low | medium | high) để giảm độ trễ với model Gemini 3.
    /// Trợ lý chat cần trả lời nhanh nên khi để trống và model là Gemini 3 thì mặc định "minimal" (suy nghĩ ít nhất).
    /// Đặt "default" để dùng mức mặc định của model. Model 2.5 không hỗ trợ tham số này nên không gửi.
    /// </summary>
    public string? ThinkingLevel(AiFeature feature)
    {
        var level = config[$"Ai:{feature}:ThinkingLevel"]?.Trim().ToLowerInvariant();
        if (level is "minimal" or "low" or "medium" or "high") return level;
        return string.IsNullOrEmpty(level) && feature == AiFeature.Chat && ModelFor(feature).StartsWith("gemini-3", StringComparison.OrdinalIgnoreCase)
            ? "minimal" : null;
    }

    private static long lastWarmUp = long.MinValue / 2;

    /// <summary>
    /// Mở sẵn kết nối HTTPS tới Gemini khi khách vừa mở khung chat (DNS + TLS mất vài trăm ms),
    /// để tin nhắn đầu tiên không phải chờ bắt tay. Không gửi khóa API, không tốn token; tối đa 1 lần/phút.
    /// </summary>
    public void WarmUp()
    {
        if (!IsConfigured || !config.GetValue("Ai:WarmUp", true)) return;
        long now = Environment.TickCount64, last = Interlocked.Read(ref lastWarmUp);
        if (now - last < 60_000 || Interlocked.CompareExchange(ref lastWarmUp, now, last) != last) return;
        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var request = new HttpRequestMessage(HttpMethod.Head, "https://generativelanguage.googleapis.com/");
                using var response = await http.SendAsync(request, cts.Token);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }
        });
    }

    /// <summary>Gửi một yêu cầu generateContent và trả về JSON gốc của nhà cung cấp.</summary>
    public async Task<JsonDocument> GenerateAsync(AiFeature feature, object body, CancellationToken ct)
    {
        var key = ApiKey;
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Chưa cấu hình khóa API cho AI.");
        var model = ModelFor(feature);
        var payload = JsonSerializer.SerializeToUtf8Bytes(body, JsonSerializerOptions.Web);
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";
        int attempts = Math.Clamp(config.GetValue("Ai:MaxAttempts", 2), 1, 3);
        var delay = TimeSpan.FromMilliseconds(Math.Clamp(config.GetValue("Ai:RetryDelayMs", 800), 0, 5000));

        for (int attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.Add("x-goog-api-key", key);
            request.Content = new ByteArrayContent(payload);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            using var response = await http.SendAsync(request, ct);
            bool transient = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
            if (transient && attempt < attempts)
            {
                log?.LogWarning("LLM {Feature} trả {Status}, thử lại lần {Attempt}.", feature, (int)response.StatusCode, attempt + 1);
                await Task.Delay(delay, ct);
                continue;
            }
            response.EnsureSuccessStatusCode();
            var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            LogUsage(feature, model, doc.RootElement);
            return doc;
        }
    }

    private static readonly JsonSerializerOptions PromptJson = new(JsonSerializerOptions.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>JSON giữ nguyên tiếng Việt (không mã hóa \uXXXX) để LLM đọc tốt và tốn ít token hơn.</summary>
    public static string ToPromptJson(object data) => JsonSerializer.Serialize(data, PromptJson);

    private void LogUsage(AiFeature feature, string model, JsonElement root)
    {
        if (log is null || root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("usageMetadata", out var usage)) return;
        static int Read(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : 0;
        log.LogInformation("LLM {Feature} ({Model}): {Prompt} token vào, {Output} token ra.",
            feature, model, Read(usage, "promptTokenCount"), Read(usage, "candidatesTokenCount"));
    }

    private static string? FirstNonEmpty(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}
