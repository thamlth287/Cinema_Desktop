namespace CinemaPOS.Api.Entities;

public sealed class BookingChatMessage
{
    public long Id { get; set; }
    public Guid CartId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string Question { get; set; } = "";
    public string Tool { get; set; } = "";
    public string Answer { get; set; } = "";
    public int? ShowtimeId { get; set; }
    public Guid? DraftKey { get; set; }
    public string? DraftJson { get; set; }
    public string? ToolCallsJson { get; set; }
    public string? UiJson { get; set; }            // phần hiển thị trên widget: lời trả lời, thẻ, nút (ChatUi)
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public int LlmCalls { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public List<CinemaPOS.Api.Services.ChatBlock> Blocks { get; set; } = [];   // thẻ do công cụ tạo trong lượt
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public CinemaPOS.Api.Services.BookingArguments? NextPage { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string? Brief { get; set; }             // câu dẫn ngắn khi đã có thẻ hiển thị chi tiết              // số lần gọi LLM trong lượt (cộng dồn vào ChatSessions)   // chuỗi tool AI đã gọi trong lượt này (tên + tham số), để đối soát
}

// Phiên chat đặt vé (spec mục 8: ChatSessions 1–n ChatMessages). Id trùng CartId của phiên Cổng khách.
public sealed class ChatSession
{
    public Guid Id { get; set; }
    public int? MemberId { get; set; }               // null = khách vãng lai
    public DateTime CreatedAtUtc { get; set; }
    public DateTime LastActivityAtUtc { get; set; }
    public int MessageCount { get; set; }
    public int LlmCallCount { get; set; }            // số lần gọi LLM, để theo dõi chi phí token
    public DateTime? HistoryClearedAtUtc { get; set; } // khách bấm "Cuộc trò chuyện mới": ẩn tin nhắn trước mốc này (vẫn giữ để đối soát đơn)
    public List<BookingChatMessage> Messages { get; set; } = [];
}
