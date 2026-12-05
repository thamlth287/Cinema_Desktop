using System.Text.Json;
using System.Text.Json.Serialization;

namespace CinemaPOS.Api.Services;

/// <summary>Nút trong khung chat. Kind = "ask" (gửi Value như khách tự gõ) hoặc "link" (mở trang nội bộ Value).</summary>
public sealed record ChatAction(string Label, string Kind, string Value)
{
    public static ChatAction Ask(string label, string question) => new(label, "ask", question);
    public static ChatAction Link(string label, string path) => new(label, "link", path);
}

/// <summary>Một thẻ: phim (có poster), suất chiếu, combo, khuyến mãi, tóm tắt đơn…</summary>
public sealed record ChatCard(string Title, string? Subtitle = null, string? Image = null, string? Text = null,
    List<string>? Lines = null, string? Highlight = null, List<ChatAction>? Actions = null);

/// <summary>Nhóm thẻ. Type: movies, showtimes, summary, list.</summary>
public sealed record ChatBlock(string Type, List<ChatCard> Cards, string? Title = null);

/// <summary>Trạng thái đặt vé hiện tại hiển thị ở đầu khung chat (Backend tính, không lấy từ LLM).</summary>
public sealed record ChatProgress(string? Movie, string? Showtime, int? Tickets, string? Seats, string? Total, string Step);

/// <summary>Phần hiển thị của một câu trả lời trong widget (lưu ở cột ChatMessages.UiJson).</summary>
public sealed record ChatUi(string Text, List<ChatBlock> Blocks, List<ChatAction> Actions, ChatProgress? Progress = null)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    public static ChatUi? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<ChatUi>(json, Json); }
        catch (JsonException) { return null; }
    }
}
