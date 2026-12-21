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

    public void DisableActions()
    {
        Actions.Clear();
        for (int i = 0; i < Blocks.Count; i++)
        {
            var block = Blocks[i];
            if (block.Cards.Any(c => c.Actions is { Count: > 0 }))
                Blocks[i] = block with { Cards = block.Cards.Select(c => c with { Actions = null }).ToList() };
        }
    }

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

    private static bool IsChatFailure(Exception ex) => ex is CustomerApiException or System.Net.Http.HttpRequestException
        or System.IO.IOException or System.Text.Json.JsonException or OperationCanceledException;

    public async Task<bool> OpenAsync()
    {
        var sending = IsSending;
        var ct = main.SessionToken;
        try
        {
            var (messages, starters) = await main.Api.ChatHistoryAsync(ct);
            if (ct.IsCancellationRequested) return false;
            if (sending || IsSending) return true;
            Starters.Clear();
            foreach (var s in starters) Starters.Add(s);
            Turns.Clear();
            foreach (var m in messages)
            {
                var turn = new ChatTurn(m.Question);
                turn.Fill(m);
                Turns.Add(turn);
            }
            foreach (var old in Turns.Take(Turns.Count - 1)) old.DisableActions();
            Progress = null;
            if (messages.Count > 0)
            {
                var live = await main.Api.ChatProgressAsync(ct);
                if (ct.IsCancellationRequested) return false;
                Progress = live;
            }
            Scrolled?.Invoke();
            return true;
        }
        catch (Exception ex) when (IsChatFailure(ex))
        {
            if (!ct.IsCancellationRequested) main.ShowError(MainViewModel.Describe(ex));
            return false;
        }
    }

    public void Clear()
    {
        Input = "";
        Turns.Clear();
        Starters.Clear();
        Progress = null;
        IsSending = false;
    }

    private CancellationTokenSource? sendingRequest;
    [RelayCommand] private void Stop() => sendingRequest?.Cancel();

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
        var ct = main.SessionToken;
        question = question.Trim();
        if (question.Length == 0 || IsSending) return;
        if (question.Length > 600) question = question[..600];
        var turn = new ChatTurn(question) { Status = "Trợ lý đang đọc yêu cầu…" };
        // Nút gợi ý chỉ giữ ở tin nhắn mới nhất (giống web): nút cũ có thể không còn đúng trạng thái đặt vé
        foreach (var old in Turns) old.DisableActions();
        Turns.Add(turn);
        Scrolled?.Invoke();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(ct);
        sendingRequest = request;
        IsSending = true;
        try
        {
            var message = await main.Api.ChatSendAsync(question,
                s => turn.Status = s,
                (text, blocks) => { turn.Preview(text, blocks); Scrolled?.Invoke(); }, request.Token);
            if (ct.IsCancellationRequested) return;
            if (message is null) throw new CustomerApiException("Trợ lý chưa trả lời được.");
            turn.Fill(message);
            Progress = message.Progress;   // null = đang tìm phim (không còn suất/ghế đang chọn)
            await main.RefreshAfterAssistantAsync();
        }
        catch (Exception ex) when (IsChatFailure(ex))
        {
            if (ct.IsCancellationRequested) return;
            turn.Status = null;
            turn.IsError = true;
            turn.Blocks.Clear();
            Progress = null;
            var reason = request.IsCancellationRequested ? "Đã dừng chờ phản hồi."
                : ex is OperationCanceledException ? "Trợ lý phản hồi quá lâu." : MainViewModel.Describe(ex);
            turn.Answer = ex is CustomerApiException { Status: not null } ? reason
                : reason + " Chưa rõ kết quả. Hãy kiểm tra ghế và đơn trước khi thử lại.";
            await main.RefreshAfterAssistantAsync();
            if (ct.IsCancellationRequested) return;
            try
            {
                var current = await main.Api.ChatProgressAsync(ct);
                if (!ct.IsCancellationRequested) Progress = current;
            }
            catch (Exception readError) when (IsChatFailure(readError))
            {
                if (!ct.IsCancellationRequested) turn.Answer += " Chưa tải lại được trạng thái đặt vé.";
            }
        }
        finally
        {
            if (sendingRequest == request) sendingRequest = null;
            if (!ct.IsCancellationRequested) { IsSending = false; Scrolled?.Invoke(); }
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
        if (IsSending) return;
        var ct = main.SessionToken;
        try
        {
            await main.Api.ChatResetAsync();
            if (ct.IsCancellationRequested) return;
            Turns.Clear();
            Progress = null;
            await main.RefreshAfterAssistantAsync();
        }
        catch (Exception ex) when (IsChatFailure(ex)) { if (!ct.IsCancellationRequested) main.ShowError(MainViewModel.Describe(ex)); }
    }
}
