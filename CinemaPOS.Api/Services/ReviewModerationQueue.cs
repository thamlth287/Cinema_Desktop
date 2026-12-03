using System.Threading.Channels;

namespace CinemaPOS.Api.Services;

/// <summary>
/// Hàng đợi kiểm duyệt đánh giá (AI-05, BR-17). Khách gửi đánh giá xong được trả về ngay;
/// PendingReviewModerationJob lấy từ hàng đợi và gọi AI ở nền nên khách không phải chờ LLM.
/// </summary>
public sealed class ReviewModerationQueue
{
    private readonly Channel<int> _channel = Channel.CreateBounded<int>(new BoundedChannelOptions(500)
        { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    /// <returns>false khi hàng đợi đầy; đánh giá vẫn ở PendingModeration và được job định kỳ duyệt lại.</returns>
    public bool Enqueue(int reviewId) => _channel.Writer.TryWrite(reviewId);

    public IAsyncEnumerable<int> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}
