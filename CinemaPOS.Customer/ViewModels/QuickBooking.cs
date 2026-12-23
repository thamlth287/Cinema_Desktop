using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Customer.ViewModels;

public sealed partial class HomeViewModel
{
    private int quickRevision;
    private List<AppScreeningDto> daily = [];
    [ObservableProperty] private DateChoice[] quickDays = [];
    [ObservableProperty] private DateChoice? quickDay;
    [ObservableProperty] private string[] quickMovies = [];
    [ObservableProperty] private string? quickMovie;
    [ObservableProperty] private string[] quickCinemas = [];
    [ObservableProperty] private string? quickCinema;
    [ObservableProperty] private AppScreeningDto[] quickShows = [];
    [ObservableProperty] private AppScreeningDto? quickShow;
    [ObservableProperty] private SeatsViewModel? quickRoom;
    [ObservableProperty] private ProductDto[] quickCombos = [];
    [ObservableProperty] private ProductDto? quickProduct;
    [ObservableProperty] private string quickHint = "";
    [ObservableProperty] private string comboHint = "Chọn suất để xem tồn kho tại rạp.";

    private void ClearRoom()
    {
        quickRevision++;
        QuickRoom?.Leave();
        QuickRoom = null;
        QuickProduct = null;
        QuickCombos = [];
        ComboHint = "Chọn suất để xem tồn kho tại rạp.";
    }

    private async Task LoadDayAsync(DateChoice choice)
    {
        ClearRoom();
        daily = [];
        QuickMovie = null;
        QuickCinema = null;
        QuickShow = null;
        QuickMovies = [];
        QuickCinemas = [];
        QuickShows = [];
        int revision = ++quickRevision;
        QuickHint = "Đang tải lịch chiếu…";
        try
        {
            var shows = await Api.ScheduleAsync(choice.Date, null);
            if (revision != quickRevision || Main.Current != this) return;
            daily = shows.Where(s => !s.IsDemo && s.StartLocal > Api.UtcNow.AddHours(7))
                .OrderBy(s => s.StartLocal).ToList();
            QuickMovies = daily.Select(s => s.Movie).Distinct().ToArray();
            QuickMovie = QuickMovies.FirstOrDefault();
            QuickHint = daily.Count == 0 ? "Ngày này chưa có suất. Hãy chọn ngày khác." : "Chọn giờ chiếu để mở sơ đồ ghế.";
        }
        catch (Exception ex) when (ex is Services.CustomerApiException or System.Net.Http.HttpRequestException or OperationCanceledException)
        {
            if (revision == quickRevision) QuickHint = MainViewModel.Describe(ex);
        }
    }

    partial void OnQuickDayChanged(DateChoice? value)
    {
        if (value != null) _ = Main.RunAsync(() => LoadDayAsync(value));
        else ClearRoom();
    }

    partial void OnQuickMovieChanged(string? value)
    {
        QuickCinema = null;
        QuickCinemas = daily.Where(s => s.Movie == value).Select(s => s.Cinema).Distinct().ToArray();
        QuickCinema = QuickCinemas.FirstOrDefault();
    }

    partial void OnQuickCinemaChanged(string? value)
    {
        QuickShow = null;
        QuickShows = daily.Where(s => s.Movie == QuickMovie && s.Cinema == value).ToArray();
    }

    partial void OnQuickShowChanged(AppScreeningDto? value)
    {
        ClearRoom();
        if (value == null)
        {
            QuickHint = "Chọn giờ chiếu để mở sơ đồ ghế.";
            return;
        }
        if (!Main.IsMember || value.AvailableSeats == 0)
        {
            _ = Main.OpenSeatsAsync(value.Id);
            return;
        }
        var revision = quickRevision;
        var room = QuickRoom = new SeatsViewModel(Main, value.Id);
        _ = Main.RunAsync(async () =>
        {
            await room.LoadAsync();
            if (revision != quickRevision) return;
            QuickHint = $"{value.Room} · {value.Format} · {value.StartLocal:HH:mm}";
            var options = await Api.QuickCombosAsync(value.Id);
            if (revision != quickRevision) return;
            QuickCombos = options.ToArray();
            ComboHint = options.Count == 0 ? "Rạp hiện hết combo." : "Chọn một phần hoặc để trống.";
        });
    }

    partial void OnQuickProductChanged(ProductDto? value)
    {
        if (QuickRoom != null) QuickRoom.QuickCombo = value;
    }

    [RelayCommand] private void RemoveCombo() => QuickProduct = null;
    [RelayCommand] private Task ExpandRoomAsync() =>
        QuickShow is { } show ? Main.OpenSeatsAsync(show.Id, combo: QuickProduct) : Task.CompletedTask;
    [RelayCommand] private Task QuickAskAsync() => Main.AskAssistantAsync(QuickShow is { } show
        ? $"Gợi ý hai ghế liền nhau và combo cho suất #{show.Id} phim {show.Movie} tại {show.Cinema}."
        : "Gợi ý phim và suất chiếu gần nhất hôm nay.");
}
