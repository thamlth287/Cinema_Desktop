using System.Collections.ObjectModel;
using System.Net.Http;
using System.Windows.Threading;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

// Một hàng ghế trên sơ đồ
public record SeatRow(string Row, List<SeatDto> Seats);

// POS-02 + POS-05 + POS-06: sơ đồ ghế, bấm ghế để giữ / bỏ giữ, đề xuất ghế liền nhau
public partial class SeatMapViewModel : ObservableObject
{
    private readonly ApiClient _api;
    private readonly SessionStore _session;
    private readonly DispatcherTimer _timer;
    private int _tick;
    private bool _busy;

    public ObservableCollection<SeatRow> Rows { get; } = new();

    // Kiểm tra trước khi giữ ghế (loại vé có hợp với ghế không...). Trả về thông báo lỗi hoặc null.
    public Func<SeatDto, string?>? BeforeHold { get; set; }
    // Giữ thành công: mỗi phần tử là 1 vé (1 ghế, hoặc 2 ghế với vé đôi)
    public event Action<SeatMapDto, List<List<SeatDto>>>? SeatsHeld;
    // Bỏ giữ từ sơ đồ: (suất, các ghế)
    public event Action<int, List<int>>? SeatsReleased;

    [ObservableProperty] private SeatMapDto? map;
    [ObservableProperty] private string headerText = "Chọn một suất chiếu để xem sơ đồ ghế";
    [ObservableProperty] private string countdownText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? message;
    [ObservableProperty] private bool messageIsError;
    public bool HasMessage => !string.IsNullOrEmpty(Message);

    public SeatMapViewModel(ApiClient api, SessionStore session)
    {
        _api = api;
        _session = session;
        // Mỗi giây cập nhật đếm ngược; mỗi 5 giây tải lại sơ đồ để thấy ghế máy khác vừa giữ
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += async (_, _) => await OnTickAsync();
    }

    public async Task OpenAsync(int showtimeId)
    {
        Message = null;
        await RefreshAsync(showtimeId);
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    public Task RefreshNowAsync() => Map is null ? Task.CompletedTask : RefreshAsync(Map.ShowtimeId);

    private async Task OnTickAsync()
    {
        if (Map is null || !_session.IsLoggedIn) { Stop(); return; }
        UpdateCountdown();
        if (++_tick % 5 == 0) await RefreshAsync(Map.ShowtimeId);
    }

    private async Task RefreshAsync(int showtimeId)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var m = await _api.GetSeatMapAsync(showtimeId, _session.CartId);
            Map = m;
            Rows.Clear();
            foreach (var g in m.Seats.GroupBy(s => s.Row))
                Rows.Add(new SeatRow(g.Key, g.OrderBy(s => s.Number).ToList()));

            HeaderText = $"{m.MovieTitle} ({m.Format})  ·  {m.RoomName}  ·  {m.StartAtLocal:HH:mm dd/MM}  ·  "
                + (m.MinutesToStart >= 0 ? $"còn {m.MinutesToStart} phút" : $"đã chiếu {-m.MinutesToStart} phút");
            UpdateCountdown();
        }
        catch (ApiException ex) { ShowError(ex.Message); }
        catch (HttpRequestException) { ShowError("Mất kết nối API."); }
        catch (TaskCanceledException) { ShowError("API phản hồi quá lâu."); }
        finally { _busy = false; }
    }

    private void UpdateCountdown()
    {
        if (Map?.MyHoldExpiresAtUtc is not DateTime exp) { CountdownText = ""; return; }
        var left = exp - DateTime.UtcNow;
        CountdownText = left > TimeSpan.Zero ? $"Giữ ghế còn {left:mm\\:ss}" : "Hết thời gian giữ ghế";
    }

    // Bấm ghế: ghế trống → giữ và thêm vào giỏ; ghế mình đang giữ → bỏ giữ và xóa khỏi giỏ
    [RelayCommand]
    private async Task ToggleSeatAsync(SeatDto seat)
    {
        if (Map is null) return;
        switch (seat.Status)
        {
            case SeatStatus.Available:
                if (BeforeHold?.Invoke(seat) is string err) { ShowError(err); return; }
                await HoldAsync([seat.Id]);
                return;
            case SeatStatus.HeldByMe:
                var ids = WithPartner(seat).Select(s => s.Id).ToList();
                try
                {
                    await _api.ReleaseAsync(new HoldRequest(Map.ShowtimeId, _session.CartId, ids));
                    SeatsReleased?.Invoke(Map.ShowtimeId, ids);
                    ShowInfo($"Đã bỏ giữ ghế {Labels(WithPartner(seat))}.");
                }
                catch (Exception ex) when (ex is ApiException or HttpRequestException) { ShowError(ex.Message); }
                await RefreshNowAsync();
                return;
            case SeatStatus.Held: ShowError("Ghế đang được máy khác giữ."); return;
            case SeatStatus.Sold: ShowError("Ghế đã bán."); return;
            case SeatStatus.Blocked: ShowError("Ghế đang bị khóa."); return;
        }
    }

    // POS-05: hệ thống đề xuất N ghế liền nhau (hoặc N cặp ghế đôi) rồi giữ luôn
    public async Task SuggestAndHoldAsync(int quantity, bool couple)
    {
        if (Map is null) { ShowError("Chọn suất chiếu trước."); return; }
        if (quantity < 1) { ShowError("Số lượng phải lớn hơn 0."); return; }

        var picked = couple ? SuggestCouplePairs(quantity) : SuggestContiguous(quantity);
        if (picked is null)
        {
            ShowError(couple ? $"Không còn đủ {quantity} cặp ghế đôi trống." : $"Không có {quantity} ghế trống liền nhau trong một hàng.");
            return;
        }
        if (BeforeHold?.Invoke(picked[0]) is string err) { ShowError(err); return; }
        await HoldAsync(picked.Select(s => s.Id).ToList());
    }

    private async Task HoldAsync(List<int> seatIds)
    {
        var m = Map!;
        try
        {
            var r = await _api.HoldAsync(new HoldRequest(m.ShowtimeId, _session.CartId, seatIds));
            // Gom ghế thành từng vé: ghế đôi theo cặp, ghế thường mỗi ghế 1 vé
            var seats = m.Seats.Where(s => r.SeatIds.Contains(s.Id)).ToList();
            var tickets = seats.Where(s => s.CoupleGroup is null).Select(s => new List<SeatDto> { s })
                .Concat(seats.Where(s => s.CoupleGroup is not null).GroupBy(s => s.CoupleGroup).Select(g => g.ToList()))
                .ToList();
            SeatsHeld?.Invoke(m, tickets);
            ShowInfo(r.Message);
        }
        catch (ApiException ex) { ShowError(ex.Message); }   // 409: máy khác vừa giữ trước
        catch (HttpRequestException) { ShowError("Mất kết nối API."); }
        await RefreshNowAsync();
    }

    // Tìm N ghế thường trống liền nhau, ưu tiên hàng giữa phòng và gần giữa hàng
    private List<SeatDto>? SuggestContiguous(int n)
    {
        var rows = Rows.Select(r => r.Seats.Where(s => s.CoupleGroup is null).OrderBy(s => s.Number).ToList())
                       .Where(r => r.Count > 0).ToList();
        int midRow = rows.Count / 2;
        List<SeatDto>? best = null;
        double bestScore = double.MaxValue;
        for (int ri = 0; ri < rows.Count; ri++)
        {
            var row = rows[ri];
            double midSeat = (row.First().Number + row.Last().Number) / 2.0;
            for (int i = 0; i + n <= row.Count; i++)
            {
                var block = row.GetRange(i, n);
                bool ok = block.All(s => s.Status == SeatStatus.Available)
                          && block.Last().Number - block.First().Number == n - 1;   // liền nhau thật
                if (!ok) continue;
                double score = Math.Abs(ri - midRow) * 10
                             + Math.Abs((block.First().Number + block.Last().Number) / 2.0 - midSeat);
                if (score < bestScore) { bestScore = score; best = block; }
            }
        }
        return best;
    }

    private List<SeatDto>? SuggestCouplePairs(int pairs)
    {
        var free = Map!.Seats.Where(s => s.CoupleGroup is not null).GroupBy(s => s.CoupleGroup)
            .Where(g => g.All(s => s.Status == SeatStatus.Available))
            .OrderBy(g => g.Key).Take(pairs).ToList();
        return free.Count < pairs ? null : free.SelectMany(g => g).ToList();
    }

    private List<SeatDto> WithPartner(SeatDto seat) =>
        seat.CoupleGroup is null ? [seat]
        : Map!.Seats.Where(s => s.CoupleGroup == seat.CoupleGroup && s.Row == seat.Row).ToList();

    private static string Labels(IEnumerable<SeatDto> seats) =>
        string.Join(", ", seats.OrderBy(s => s.Number).Select(s => $"{s.Row}{s.Number}"));

    private void ShowInfo(string msg) { Message = msg; MessageIsError = false; }
    private void ShowError(string msg) { Message = msg; MessageIsError = true; }
}
