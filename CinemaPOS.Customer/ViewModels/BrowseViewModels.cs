using System.Collections.ObjectModel;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Customer.ViewModels;

public sealed record DateChoice(DateOnly Date, string Label)
{
    public static List<DateChoice> NextDays(int days = 7)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        return Enumerable.Range(0, days).Select(i =>
        {
            var d = today.AddDays(i);
            var dow = d.DayOfWeek == DayOfWeek.Sunday ? "CN" : "T" + ((int)d.DayOfWeek + 1);
            return new DateChoice(d, i == 0 ? $"Hôm nay {d:dd/MM}" : i == 1 ? $"Ngày mai {d:dd/MM}" : $"{dow} {d:dd/MM}");
        }).ToList();
    }
}

/// <summary>Trang chủ: phim đang chiếu / sắp chiếu, tìm theo tên (gõ không dấu được), câu hỏi gợi ý cho trợ lý.</summary>
public sealed partial class HomeViewModel(MainViewModel main) : PageViewModel(main)
{
    public ObservableCollection<AppMovieDto> Movies { get; } = [];
    public IReadOnlyList<string> Questions { get; } =
        ["Hôm nay có phim gì hay?", "Gợi ý phim cho mình", "Phim nào hợp cho trẻ em?", "Giá vé bao nhiêu?", "Có khuyến mãi không?"];

    [ObservableProperty] private string status = "now";
    [ObservableProperty] private string search = "";
    [ObservableProperty] private bool isEmpty;
    public string Heading => Status == "upcoming" ? "Phim sắp chiếu" : "Phim đang chiếu";

    public override async Task LoadAsync()
    {
        var list = await Api.MoviesAsync(Status, Search);
        Movies.Clear();
        foreach (var m in list) Movies.Add(m);
        IsEmpty = Movies.Count == 0;
        OnPropertyChanged(nameof(Heading));
    }

    [RelayCommand] private Task ShowNowAsync() { Status = "now"; return Main.RunAsync(LoadAsync); }
    [RelayCommand] private Task ShowUpcomingAsync() { Status = "upcoming"; return Main.RunAsync(LoadAsync); }
    [RelayCommand] private Task FindAsync() => Main.RunAsync(LoadAsync);
    [RelayCommand] private Task OpenAsync(AppMovieDto movie) => Main.OpenMovieAsync(movie.Id, movie.NextShowLocal is { } d ? DateOnly.FromDateTime(d) : null);
    [RelayCommand] private Task AskAsync(string question) => Main.AskAssistantAsync(question);
}

public sealed partial class ReviewItem(AppReviewDto review) : ObservableObject
{
    public AppReviewDto Review { get; } = review;
    public string Stars => new string('★', Review.Rating) + new string('☆', 5 - Review.Rating);
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Display), nameof(IsHidden))] private bool isRevealed;
    public bool IsHidden => Review.IsSpoiler && !IsRevealed;
    public string Display => IsHidden ? "Đánh giá này có tiết lộ nội dung phim (spoiler). Bấm \"Xem\" nếu bạn vẫn muốn đọc." : Review.Content;
    [RelayCommand] private void Reveal() => IsRevealed = true;
}

/// <summary>Chi tiết phim: thông tin, AI tóm tắt đánh giá, đánh giá khán giả (che spoiler), suất chiếu theo ngày, trailer, viết đánh giá.</summary>
public sealed partial class MovieViewModel(MainViewModel main, int movieId, DateOnly? date) : PageViewModel(main)
{
    public List<DateChoice> Dates { get; } = DateChoice.NextDays();
    public ObservableCollection<AppScreeningDto> Screenings { get; } = [];
    public ObservableCollection<ReviewItem> Reviews { get; } = [];
    public IReadOnlyList<int> RatingChoices { get; } = [5, 4, 3, 2, 1];

    [ObservableProperty] private AppMovieDetailDto? detail;
    [ObservableProperty] private DateChoice? selectedDate;
    [ObservableProperty] private bool noScreenings;
    [ObservableProperty] private int newRating = 5;
    [ObservableProperty] private string newContent = "";
    private bool loading;

    public override async Task LoadAsync()
    {
        loading = true;
        try
        {
            var day = SelectedDate?.Date ?? date ?? Dates[0].Date;
            Detail = await Api.MovieAsync(movieId, day);
            SelectedDate = Dates.FirstOrDefault(d => d.Date == Detail.Date) ?? new DateChoice(Detail.Date, $"{Detail.Date:dd/MM}");
            Reviews.Clear();
            foreach (var r in Detail.Reviews) Reviews.Add(new ReviewItem(r));
            FillScreenings(Detail.Screenings);
        }
        finally { loading = false; }
    }

    private void FillScreenings(IEnumerable<AppScreeningDto> list)
    {
        Screenings.Clear();
        foreach (var s in list.Where(s => s.StartLocal > DateTime.UtcNow.AddHours(7))) Screenings.Add(s);
        NoScreenings = Screenings.Count == 0;
    }

    partial void OnSelectedDateChanged(DateChoice? value)
    {
        if (loading || value is null) return;
        _ = Main.RunAsync(async () => FillScreenings((await Api.MovieAsync(movieId, value.Date)).Screenings));
    }

    [RelayCommand] private Task PickAsync(AppScreeningDto show) => Main.OpenSeatsAsync(show.Id);
    [RelayCommand] private void Trailer() { if (Detail is { } d) Main.OpenTrailer(d.Movie.Id, d.Movie.Title); }
    [RelayCommand] private Task AskAsync() => Detail is { } d ? Main.AskAssistantAsync($"Phim {d.Movie.Title} có hay không, hợp với ai?") : Task.CompletedTask;

    [RelayCommand]
    private Task SubmitReviewAsync() => Main.RunAsync(async () =>
    {
        var result = await Api.ReviewAsync(movieId, NewRating, NewContent.Trim());
        if (!result.Ok) { Main.ShowError(result.Message ?? "Chưa gửi được đánh giá."); return; }
        Main.ShowInfo(result.Value?.Message ?? "Đã nhận đánh giá của bạn.");
        NewContent = "";
        await LoadAsync();
    });
}

/// <summary>Lịch chiếu theo ngày của tất cả phim.</summary>
public sealed partial class ScheduleViewModel(MainViewModel main) : PageViewModel(main)
{
    public List<DateChoice> Dates { get; } = DateChoice.NextDays();
    public ObservableCollection<AppScreeningDto> Shows { get; } = [];
    [ObservableProperty] private DateChoice? selectedDate;
    [ObservableProperty] private bool isEmpty;

    public override async Task LoadAsync()
    {
        SelectedDate ??= Dates[0];
        var now = DateTime.UtcNow.AddHours(7);
        var list = await Api.ScheduleAsync(SelectedDate.Date);
        Shows.Clear();
        foreach (var s in list.Where(s => s.StartLocal > now)) Shows.Add(s);
        IsEmpty = Shows.Count == 0;
    }

    partial void OnSelectedDateChanged(DateChoice? oldValue, DateChoice? newValue)
    {
        if (oldValue is not null && newValue is not null) _ = Main.RunAsync(LoadAsync);
    }

    [RelayCommand] private Task PickAsync(AppScreeningDto show) => Main.OpenSeatsAsync(show.Id);
    [RelayCommand] private Task MovieAsync(AppScreeningDto show) => Main.OpenMovieAsync(show.MovieId, SelectedDate?.Date);
}

/// <summary>Vé của tôi: đơn trong phiên này; thành viên thấy toàn bộ đơn đã mua.</summary>
public sealed partial class TicketsViewModel(MainViewModel main) : PageViewModel(main)
{
    public ObservableCollection<AppBookingDto> Bookings { get; } = [];
    [ObservableProperty] private bool isEmpty;
    public bool IsMember => Main.IsMember;

    public override async Task LoadAsync()
    {
        var list = await Api.BookingsAsync();
        Bookings.Clear();
        foreach (var b in list) Bookings.Add(b);
        IsEmpty = Bookings.Count == 0;
        OnPropertyChanged(nameof(IsMember));
    }

    [RelayCommand]
    private Task OpenAsync(AppBookingDto booking) =>
        Main.RunAsync(async () => await Main.OpenReceiptAsync(await Api.BookingAsync(booking.OrderId, booking.ShowtimeId)));
}
