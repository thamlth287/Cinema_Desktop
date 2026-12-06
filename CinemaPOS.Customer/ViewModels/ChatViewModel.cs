using System.Collections.ObjectModel;
using CinemaPOS.Customer.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Customer.ViewModels;

/// <summary>Một lượt trong khung chat: câu khách hỏi và câu trả lời (văn bản, thẻ, nút) của trợ lý.</summary>
public sealed partial class ChatTurn : ObservableObject
{
    public ChatTurn(string question) => Question = question;
    public string Question { get; }
    [ObservableProperty] private string? answer;
    [ObservableProperty] private string? status;
    [ObservableProperty] private bool isError;
    public ObservableCollection<ChatBlockView> Blocks { get; } = [];
    public ObservableCollection<ChatActionView> Actions { get; } = [];
    [ObservableProperty] private ChatProgressView? progress;

    /// <summary>Thẻ dữ liệu đến trước lời tư vấn: hiển thị ngay, sẽ được thay bằng tin nhắn hoàn chỉnh.</summary>
    public void Preview(string text, List<ChatBlockView> blocks)
    {
        Answer = string.IsNullOrWhiteSpace(text) ? "Kết quả từ hệ thống:" : text;
        Blocks.Clear();
        foreach (var b in blocks) Blocks.Add(b);
    }

    public void Fill(ChatMessageView message)
    {
        Status = null;
        Answer = message.Text;
        Blocks.Clear();
        foreach (var b in message.Blocks ?? []) Blocks.Add(b);
        Actions.Clear();
        foreach (var a in message.Actions ?? []) Actions.Add(a);
        Progress = message.Progress;
    }
}

/// <summary>
/// Trợ lý AI trong app: dùng chung hội thoại, công cụ và luật an toàn với widget web (Backend quyết định mọi dữ liệu,
/// AI chỉ gợi ý). Nút "ask" gửi câu hỏi như khách tự gõ; nút "link" mở màn hình tương ứng của app.
/// </summary>
public sealed partial class ChatViewModel(MainViewModel main) : ObservableObject
{
    private bool loaded;
    public ObservableCollection<ChatTurn> Turns { get; } = [];
    public ObservableCollection<ChatActionView> Starters { get; } = [];
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SendInputCommand))] private string input = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SendInputCommand))] private bool isSending;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ProgressTitle), nameof(ProgressDetail))] private ChatProgressView? progress;
    public event Action? Scrolled;

    /// <summary>Bước đặt vé hiện tại bằng tiếng Việt (Backend gửi mã bước).</summary>
    public string ProgressTitle => Progress?.Step switch
    {
        "movie" => "Đã chọn phim · chưa chọn suất",
        "showtime" => "Đã chọn suất · chưa giữ ghế",
        "seats_held" => "Đang giữ ghế cho bạn",
        "draft" => "Đơn nháp chờ bạn xác nhận",
        _ => "Đang tìm phim",
    };

    public string ProgressDetail
    {
        get
        {
            if (Progress is not { } p) return "";
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(p.Movie)) parts.Add(p.Movie);
            if (!string.IsNullOrEmpty(p.Showtime)) parts.Add("Suất " + p.Showtime);
            if (!string.IsNullOrEmpty(p.Seats)) parts.Add("Ghế " + p.Seats);
            if (!string.IsNullOrEmpty(p.Total)) parts.Add("Tạm tính " + p.Total);
            return string.Join(" · ", parts);
        }
    }

    public async Task OpenAsync()
    {
        if (loaded) return;
        try
        {
            var (messages, starters) = await main.Api.ChatHistoryAsync();
            Starters.Clear();
            foreach (var s in starters) Starters.Add(s);
            Turns.Clear();
            foreach (var m in messages)
            {
                var turn = new ChatTurn(m.Question);
                turn.Fill(m);
                Turns.Add(turn);
            }
            foreach (var old in Turns.Take(Turns.Count - 1)) old.Actions.Clear();
            Progress = messages.LastOrDefault()?.Progress;
            loaded = true;
            Scrolled?.Invoke();
        }
        catch (Exception ex) when (ex is CustomerApiException or System.Net.Http.HttpRequestException) { main.ShowError(MainViewModel.Describe(ex)); }
    }

    public void Clear() { Turns.Clear(); Progress = null; loaded = false; }

    private bool CanSend() => !IsSending && !string.IsNullOrWhiteSpace(Input);

    [RelayCommand(CanExecute = nameof(CanSend))]
    private Task SendInputAsync()
    {
        var text = Input;
        Input = "";
        return SendAsync(text);
    }

    public async Task SendAsync(string question)
    {
        question = question.Trim();
        if (question.Length == 0 || IsSending) return;
        if (question.Length > 600) question = question[..600];
        var turn = new ChatTurn(question) { Status = "Trợ lý đang đọc yêu cầu…" };
        // Nút gợi ý chỉ giữ ở tin nhắn mới nhất (giống web): nút cũ có thể không còn đúng trạng thái đặt vé
        foreach (var old in Turns) old.Actions.Clear();
        Turns.Add(turn);
        Scrolled?.Invoke();
        IsSending = true;
        try
        {
            var dispatcher = System.Windows.Application.Current.Dispatcher;
            var message = await main.Api.ChatSendAsync(question,
                s => dispatcher.Invoke(() => turn.Status = s),
                (text, blocks) => dispatcher.Invoke(() => { turn.Preview(text, blocks); Scrolled?.Invoke(); }));
            if (message is null) throw new CustomerApiException("Trợ lý chưa trả lời được.");
            turn.Fill(message);
            Progress = message.Progress;   // null = đang tìm phim (không còn suất/ghế đang chọn)
            await main.RefreshAfterAssistantAsync();
        }
        catch (Exception ex) when (ex is CustomerApiException or System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            turn.Status = null;
            turn.IsError = true;
            turn.Answer = MainViewModel.Describe(ex) + " Bạn vẫn có thể đặt vé trực tiếp trên màn hình chính.";
        }
        finally
        {
            IsSending = false;
            Scrolled?.Invoke();
        }
    }

    [RelayCommand]
    private async Task ActionAsync(ChatActionView action)
    {
        if (action.Kind == "ask") await SendAsync(action.Value);
        else if (action.Kind == "link") await main.HandleLinkAsync(action.Value);
    }

    [RelayCommand]
    private async Task NewAsync()
    {
        try
        {
            await main.Api.ChatResetAsync();
            Turns.Clear();
            Progress = null;
        }
        catch (Exception ex) when (ex is CustomerApiException or System.Net.Http.HttpRequestException) { main.ShowError(MainViewModel.Describe(ex)); }
    }
}
