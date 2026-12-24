using System.Collections.ObjectModel;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Windows.Threading;

namespace CinemaPOS.Customer.ViewModels;

public sealed record DateChoice(DateOnly Date, string Label)
{
    public static DateChoice For(DateOnly d, DateOnly today)
    {
        int offset = d.DayNumber - today.DayNumber;
        var dow = d.DayOfWeek == DayOfWeek.Sunday ? "Chủ nhật" : "Thứ " + ((int)d.DayOfWeek + 1);
        var prefix = offset == 0 ? "hôm nay, " : offset == 1 ? "ngày mai, " : "";
        return new DateChoice(d, $"Suất chiếu {prefix}{dow} {d:dd/MM/yyyy}");
    }
}

/// <summary>Ô suất chiếu giống web: giờ, phòng, "Còn N vé trống" / "Chỉ còn N vé trống" / "Hết vé" và nút đặt.</summary>
public sealed record ShowItem(AppScreeningDto Show, string Detail, bool Primary)
{
    public bool IsSoldOut => !Show.IsDemo && Show.AvailableSeats <= 0;
    public bool IsLow => CanBook && !IsSoldOut && Show.AvailableSeats <= 10;
    public bool CanBook => !Show.IsDemo;
    public string Availability => Show.IsDemo ? "Lịch demo" : IsSoldOut ? "Hết vé" : IsLow ? $"Chỉ còn {Show.AvailableSeats} vé trống" : $"Còn {Show.AvailableSeats} vé trống";
    public string ActionLabel => Show.IsDemo ? "Chỉ xem" : IsSoldOut ? "Chờ ghế" : Primary ? "Đặt vé" : "Chọn ghế";
}

/// <summary>Một nút số trang trong thanh phân trang.</summary>
public sealed record PageButton(int Number, bool IsCurrent);

/// <summary>Một kệ phim cuộn ngang trên trang chủ ("Phim hot", "Có suất hôm nay"…).</summary>
public sealed record MovieShelf(string Title, List<AppMovieDto> Movies);

/// <summary>Một slide của carousel "Phim hot".</summary>
public sealed partial class HeroSlide(AppMovieDto movie, int index) : ObservableObject
{
    public AppMovieDto Movie { get; } = movie;
    public int Index { get; } = index;
    [ObservableProperty] private bool isActive;
}

/// <summary>Suất chiếu gom theo rạp (Chi tiết phim) hoặc theo phim (Lịch chiếu).</summary>
public sealed record ShowGroup(string Title, string Subtitle, int MovieId, string? Poster, List<ShowItem> Shows);

/// <summary>
/// Trang chủ giống Cổng khách web: carousel "Phim hot" tự chuyển 5 giây/lần, các kệ phim cuộn ngang
/// (Phim hot, Có suất hôm nay, Có lịch sắp tới…). Vẫn giữ tab Đang chiếu/Sắp chiếu, ô tìm phim và câu hỏi nhanh cho trợ lý.
/// </summary>
public sealed partial class HomeViewModel : PageViewModel
{
    private readonly DispatcherTimer heroTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    public HomeViewModel(MainViewModel main) : base(main)
    {
        heroTimer.Tick += (_, _) => { if (Slides.Count > 1) Select(HeroIndex + 1); };
    }

    private IReadOnlyList<AppMovieDto> catalog = [];
    public string[] Durations { get; } = ["Mọi thời lượng", "Đến 90 phút", "Đến 120 phút", "Đến 150 phút"];
    [ObservableProperty] private string[] genres = ["Mọi thể loại"];
    [ObservableProperty] private string genre = "Mọi thể loại";
    [ObservableProperty] private int durationIndex;
    [ObservableProperty] private AppMovieDto[] picks = [];
    [ObservableProperty] private bool showPicks;

    partial void OnGenreChanged(string value) => UpdatePicks();
    partial void OnDurationIndexChanged(int value) => UpdatePicks();

    private void UpdatePicks()
    {
        int limit = DurationIndex switch { 1 => 90, 2 => 120, 3 => 150, _ => 0 };
        Picks = CinemaPlanner.Shortlist(catalog, Api.UtcNow.AddHours(7), Genre == Genres[0] ? null : Genre, limit);
    }

    [RelayCommand]
    private void TogglePicks()
    {
        ShowPicks = !ShowPicks;
        if (ShowPicks) UpdatePicks();
    }

    [RelayCommand]
    private Task ConsultAsync()
    {
        UpdatePicks();
        if (Picks.Length == 0) return Task.CompletedTask;
        var options = Picks.Select(m => $"{m.Title} ({m.AgeRating}, {m.DurationMinutes} phút)");
        return Main.AskAssistantAsync($"Tư vấn giúp mình nên xem phim nào trong danh sách {string.Join("; ", options)}. So sánh đối tượng phù hợp, không tiết lộ nội dung phim.");
    }

    public ObservableCollection<MovieShelf> Shelves { get; } = [];
    public ObservableCollection<HeroSlide> Slides { get; } = [];
    public IReadOnlyList<string> Questions { get; } =
        ["Tối nay sau 18h còn suất nào?", "Hôm nay có phim gì hay?", "Gợi ý phim cho mình", "Phim nào hợp cho trẻ em?", "Giá vé bao nhiêu?", "Có khuyến mãi không?"];

    [ObservableProperty] private string status = "now";
    [ObservableProperty] private string search = "";
    [ObservableProperty] private bool isEmpty;
    [ObservableProperty] private HeroSlide? hero;
    [ObservableProperty] private int heroIndex;
    [ObservableProperty] private bool heroPaused;
    public bool HasHero => Slides.Count > 0;
    public bool HasManySlides => Slides.Count > 1;
    public string Heading => Status == "upcoming" ? "Phim sắp chiếu" : "Phim đang chiếu";

    public override async Task LoadAsync()
    {
        var query = Search.Trim();
        var list = await Api.MoviesAsync(Status, query);
        var today = DateOnly.FromDateTime(Api.UtcNow.AddHours(7));
        QuickDay = null;
        QuickDays = Enumerable.Range(0, 10).Select(i => DateChoice.For(today.AddDays(i), today)).ToArray();
        var sorted = list.OrderBy(m => m.NextShowLocal ?? DateTime.MaxValue).ThenBy(m => m.Title).ToList();

        heroTimer.Stop();
        catalog = sorted;
        var previousGenre = Genre;
        Genres = ["Mọi thể loại", .. sorted.SelectMany(CinemaPlanner.Genres).Distinct(StringComparer.OrdinalIgnoreCase).Order()];
        Genre = Genres.Contains(previousGenre) ? previousGenre : Genres[0];
        UpdatePicks();

        // Phim hot: tối đa 5 phim có suất gần nhất (giống web). Chỉ tính lại ở tab Đang chiếu khi không tìm kiếm.
        if (Status == "now" && query.Length == 0)
        {
            var featured = sorted.Where(m => m.NextShowLocal.HasValue).Take(5).ToList();
            if (featured.Count == 0) featured = sorted.Take(5).ToList();
            Slides.Clear();
            for (int i = 0; i < featured.Count; i++) Slides.Add(new HeroSlide(featured[i], i));
            HeroIndex = 0;
            Select(0);
            OnPropertyChanged(nameof(HasHero));
            OnPropertyChanged(nameof(HasManySlides));
            RestartTimer();
            if (sorted.Count > 0 && Main.Current == this) QuickDay = QuickDays[0];
        }

        Shelves.Clear();
        if (query.Length > 0)
        {
            if (sorted.Count > 0) Shelves.Add(new MovieShelf($"Kết quả cho \"{query}\"", sorted));
        }
        else if (Status == "upcoming")
        {
            if (sorted.Count > 0) Shelves.Add(new MovieShelf("Phim sắp chiếu", sorted));
        }
        else
        {
            if (Slides.Count > 0) Shelves.Add(new MovieShelf("Phim hot", Slides.Select(s => s.Movie).ToList()));
            foreach (var group in sorted.GroupBy(m => m.NextShowLocal is not { } next ? "Chưa có lịch chiếu"
                         : DateOnly.FromDateTime(next) == today ? "Có suất hôm nay" : "Có lịch sắp tới"))
                Shelves.Add(new MovieShelf(group.Key, group.ToList()));
        }
        IsEmpty = sorted.Count == 0;
        OnPropertyChanged(nameof(Heading));
    }

    private void Select(int index)
    {
        if (Slides.Count == 0) { Hero = null; return; }
        HeroIndex = (index % Slides.Count + Slides.Count) % Slides.Count;
        foreach (var slide in Slides) slide.IsActive = slide.Index == HeroIndex;
        Hero = Slides[HeroIndex];
    }

    partial void OnSearchChanged(string value) => RestartTimer();

    private void RestartTimer()
    {
        heroTimer.Stop();
        if (!HeroPaused && Status == "now" && Search.Length == 0 && Slides.Count > 1) heroTimer.Start();
    }

    [RelayCommand] private void Preview(AppMovieDto movie) => Main.OpenTrailer(movie.Id, movie.Title);
    [RelayCommand] private void NextSlide() { Select(HeroIndex + 1); RestartTimer(); }
    [RelayCommand] private void PrevSlide() { Select(HeroIndex - 1); RestartTimer(); }
    [RelayCommand] private void GoToSlide(HeroSlide slide) { Select(slide.Index); RestartTimer(); }
    [RelayCommand] private void TogglePause() { HeroPaused = !HeroPaused; RestartTimer(); }

    [RelayCommand] private Task ShowNowAsync() { Status = "now"; Search = ""; return Main.RunAsync(LoadAsync); }
    [RelayCommand] private Task ShowUpcomingAsync() { Status = "upcoming"; Search = ""; return Main.RunAsync(LoadAsync); }
    [RelayCommand] private Task FindAsync() => Main.RunAsync(LoadAsync);
    [RelayCommand] private Task OpenAsync(AppMovieDto movie) => Main.OpenMovieAsync(movie.Id, NextDay(movie));
    /// <summary>Nút "Đặt vé" trên thẻ phim: mở chi tiết phim và cuộn ngay tới Lịch chiếu.</summary>
    [RelayCommand] private Task BookAsync(AppMovieDto movie) => Main.OpenMovieAsync(movie.Id, NextDay(movie), focusSchedule: true);
    [RelayCommand] private Task AskAsync(string question) => Main.AskAssistantAsync(question);

    private static DateOnly? NextDay(AppMovieDto movie) => movie.NextShowLocal is { } d ? DateOnly.FromDateTime(d) : null;

    public override void Leave() { heroTimer.Stop(); ClearRoom(); }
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

public sealed record StarFilterOption(int Stars, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Chi tiết phim: thông tin, AI tóm tắt đánh giá, đánh giá khán giả (che spoiler, lọc sao/spoiler), suất chiếu theo ngày, trailer, viết đánh giá.</summary>
public sealed partial class MovieViewModel(MainViewModel main, int movieId, DateOnly? date, bool focusSchedule = false) : PageViewModel(main)
{
    /// <summary>Mở từ nút "Đặt vé": màn hình cuộn tới phần Lịch chiếu sau khi tải xong.</summary>
    public bool FocusSchedule { get; set; } = focusSchedule;
    public ObservableCollection<ShowGroup> CinemaGroups { get; } = [];
    /// <summary>Ngày đang mở của lịch DatePicker (giờ Việt Nam).</summary>
    public DateTime Today => Api.UtcNow.AddHours(7).Date;
    /// <summary>Ngày khách chọn trong ô ngày; chỉ tải suất chiếu khi bấm "Xem suất chiếu".</summary>
    [ObservableProperty] private DateTime? pickedDate;
    /// <summary>Ngày của danh sách suất chiếu đang hiện.</summary>
    [ObservableProperty] private DateChoice? shownDate;
    public ObservableCollection<AppScreeningDto> Screenings { get; } = [];
    /// <summary>Đánh giá chia trang, mỗi trang 10 đánh giá; thanh phân trang « ‹ 1 2 3 › » bên dưới.</summary>
    public ObservableCollection<ReviewItem> Reviews { get; } = [];
    public ObservableCollection<PageButton> ReviewPages { get; } = [];
    public ObservableCollection<StarFilterOption> StarFilterOptions { get; } = [];
    public const int ReviewPageSize = 10;
    private List<ReviewItem> allReviews = [];
    private List<ReviewItem> filteredReviews = [];
    [ObservableProperty] private StarFilterOption? selectedStarFilter;
    [ObservableProperty] private bool hideSpoilers;
    [ObservableProperty] private int reviewPage = 1;
    public int AllReviewCount => allReviews.Count;
    public int TotalReviews => filteredReviews.Count;
    public int ReviewPageCount => Math.Max(1, (filteredReviews.Count + ReviewPageSize - 1) / ReviewPageSize);
    public bool HasReviewPages => ReviewPageCount > 1;
    public bool CanPrevReviews => ReviewPage > 1;
    public bool CanNextReviews => ReviewPage < ReviewPageCount;
    public bool HasActiveReviewFilter => (SelectedStarFilter?.Stars ?? 0) > 0 || HideSpoilers;
    public string EmptyReviewMessage => allReviews.Count == 0
        ? "Chưa có đánh giá công khai."
        : "Không có đánh giá nào khớp bộ lọc hiện tại.";
    /// <summary>"1 - 10 / 39 đánh giá"</summary>
    public string ReviewRange => filteredReviews.Count == 0 ? ""
        : $"{(ReviewPage - 1) * ReviewPageSize + 1} - {Math.Min(ReviewPage * ReviewPageSize, filteredReviews.Count)} / {filteredReviews.Count} đánh giá";

    public AppMyReviewDto? MyReview => Detail?.MyReview;
    public string MyReviewStars => MyReview is { } r ? new string('★', r.Rating) + new string('☆', 5 - r.Rating) : "";
    public bool IsMyReviewPending => MyReview?.Status == "PendingModeration";
    public string MyReviewStatusLabel => MyReview?.Status switch
    {
        "PendingModeration" => "Đang chờ AI/quản lý kiểm duyệt (chỉ mình bạn thấy lúc này)",
        "Hidden" => "Đã bị ẩn bởi hệ thống kiểm duyệt",
        "Approved" => "Đã đăng công khai",
        _ => "",
    };

    partial void OnSelectedStarFilterChanged(StarFilterOption? value) => ApplyReviewFilter();
    partial void OnHideSpoilersChanged(bool value) => ApplyReviewFilter();

    private void RebuildStarFilterOptions()
    {
        int currentStars = SelectedStarFilter?.Stars ?? 0;
        StarFilterOptions.Clear();
        StarFilterOptions.Add(new(0, $"Tất cả ({allReviews.Count})"));
        for (int star = 5; star >= 1; star--)
        {
            int count = allReviews.Count(r => r.Review.Rating == star);
            StarFilterOptions.Add(new(star, $"{star} sao ({count})"));
        }
        SelectedStarFilter = StarFilterOptions.FirstOrDefault(o => o.Stars == currentStars) ?? StarFilterOptions[0];
    }

    private void ApplyReviewFilter()
    {
        int stars = SelectedStarFilter?.Stars ?? 0;
        filteredReviews = allReviews
            .Where(r => (stars == 0 || r.Review.Rating == stars) && (!HideSpoilers || !r.Review.IsSpoiler))
            .ToList();
        ShowReviewPage(1);
        OnPropertyChanged(nameof(HasActiveReviewFilter));
        OnPropertyChanged(nameof(EmptyReviewMessage));
        OnPropertyChanged(nameof(AllReviewCount));
    }

    [RelayCommand]
    private void ClearReviewFilters()
    {
        HideSpoilers = false;
        if (StarFilterOptions.Count > 0) SelectedStarFilter = StarFilterOptions[0];
    }

    private void ShowReviewPage(int page)
    {
        ReviewPage = Math.Clamp(page, 1, ReviewPageCount);
        Reviews.Clear();
        foreach (var r in filteredReviews.Skip((ReviewPage - 1) * ReviewPageSize).Take(ReviewPageSize)) Reviews.Add(r);
        // Hiện tối đa 5 số trang quanh trang đang xem
        int from = Math.Max(1, Math.Min(ReviewPage - 2, ReviewPageCount - 4));
        int to = Math.Min(ReviewPageCount, from + 4);
        ReviewPages.Clear();
        for (int i = from; i <= to; i++) ReviewPages.Add(new PageButton(i, i == ReviewPage));
        OnPropertyChanged(nameof(TotalReviews));
        OnPropertyChanged(nameof(ReviewPageCount));
        OnPropertyChanged(nameof(HasReviewPages));
        OnPropertyChanged(nameof(CanPrevReviews));
        OnPropertyChanged(nameof(CanNextReviews));
        OnPropertyChanged(nameof(ReviewRange));
    }

    [RelayCommand] private void FirstReviews() => ShowReviewPage(1);
    [RelayCommand] private void PrevReviews() => ShowReviewPage(ReviewPage - 1);
    [RelayCommand] private void NextReviews() => ShowReviewPage(ReviewPage + 1);
    [RelayCommand] private void LastReviews() => ShowReviewPage(ReviewPageCount);
    [RelayCommand] private void GoToReviews(PageButton page) => ShowReviewPage(page.Number);
    public IReadOnlyList<int> RatingChoices { get; } = [5, 4, 3, 2, 1];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(MyReview), nameof(MyReviewStars), nameof(IsMyReviewPending), nameof(MyReviewStatusLabel))]
    private AppMovieDetailDto? detail;
    [ObservableProperty] private bool noScreenings;
    [ObservableProperty] private int newRating = 5;
    [ObservableProperty] private string newContent = "";

    public override async Task LoadAsync()
    {
        var day = ShownDate?.Date ?? date ?? Api.Today;
        Detail = await Api.MovieAsync(movieId, day);
        Show(Detail.Date);
        allReviews = Detail.Reviews.Select(r => new ReviewItem(r)).ToList();
        RebuildStarFilterOptions();
        ApplyReviewFilter();
        FillScreenings(Detail.Screenings);
    }

    [RelayCommand]
    private Task RefreshReviewsAsync() => Main.RunAsync(LoadAsync);

    private void FillScreenings(IEnumerable<AppScreeningDto> list)
    {
        Screenings.Clear();
        foreach (var s in list.Where(s => s.StartLocal > Api.UtcNow.AddHours(7))) Screenings.Add(s);
        CinemaGroups.Clear();
        foreach (var cinema in Screenings.GroupBy(s => s.Cinema))
            CinemaGroups.Add(new ShowGroup(cinema.Key, cinema.First().Address, 0, null,
                cinema.Select(s => new ShowItem(s, $"Đến {s.EndLocal:HH:mm} · {s.Room}", Primary: false)).ToList()));
        NoScreenings = Screenings.Count == 0;
    }

    private void Show(DateOnly day)
    {
        ShownDate = DateChoice.For(day, Api.Today);
        PickedDate = day >= Api.Today ? day.ToDateTime(TimeOnly.MinValue) : null;
    }

    /// <summary>Nút "Xem suất chiếu": tải suất chiếu của ngày trong ô ngày (không nhận ngày đã qua).</summary>
    [RelayCommand]
    private Task ShowScreeningsAsync()
    {
        var day = PickedDate is { } picked ? DateOnly.FromDateTime(picked) : Api.Today;
        if (day < Api.Today) day = Api.Today;
        return Main.RunAsync(async () =>
        {
            FillScreenings((await Api.MovieAsync(movieId, day)).Screenings);
            Show(day);
        });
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
        if (IsMyReviewPending) _ = PollModerationAsync(Main.SessionToken);
    });

    private async Task PollModerationAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
            if (ct.IsCancellationRequested || Main.Current != this || !IsMyReviewPending) return;
            await LoadAsync();
        }
        catch (Exception) { }
    }
}

/// <summary>Lịch chiếu theo ngày của tất cả phim.</summary>
public sealed partial class ScheduleViewModel(MainViewModel main) : PageViewModel(main)
{
    /// <summary>Ngày đang mở của lịch DatePicker (giờ Việt Nam).</summary>
    public DateTime Today => Api.UtcNow.AddHours(7).Date;
    /// <summary>Ngày khách chọn trong ô ngày; chỉ tải lịch khi bấm "Xem suất chiếu".</summary>
    [ObservableProperty] private DateTime? pickedDate;
    /// <summary>Ngày của lịch chiếu đang hiện.</summary>
    [ObservableProperty] private DateChoice shownDate = DateChoice.For(main.Api.Today, main.Api.Today);
    [ObservableProperty] private AppCinemaDto? selectedCinema;
    public ObservableCollection<AppCinemaDto> Cinemas { get; } = [];
    public ObservableCollection<AppScreeningDto> Shows { get; } = [];
    /// <summary>Suất chiếu gom theo phim: ảnh phim bên trái, các ô giờ chiếu bên phải (giống trang Lịch chiếu web).</summary>
    public ObservableCollection<ShowGroup> Movies { get; } = [];
    [ObservableProperty] private bool isEmpty;
    private Dictionary<int, string?>? posters;
    public IReadOnlyList<TimeWindow> Windows => CinemaPlanner.Windows;
    public string[] PartyOptions { get; } = ["Mọi số lượng", "1 người", "2 người", "3 người", "4 người", "5 người", "6 người"];
    [ObservableProperty] private TimeWindow window = CinemaPlanner.Windows[0];
    [ObservableProperty] private int party;
    [ObservableProperty] private string[] formats = ["Mọi định dạng"];
    [ObservableProperty] private string format = "Mọi định dạng";
    [ObservableProperty] private string resultSummary = "";

    partial void OnWindowChanged(TimeWindow value) => ApplyFilters();
    partial void OnPartyChanged(int value) => ApplyFilters();
    partial void OnFormatChanged(string value) => ApplyFilters();

    [RelayCommand]
    private void ClearFilters()
    {
        Window = Windows[0];
        Party = 0;
        Format = Formats[0];
    }

    public override async Task LoadAsync()
    {
        var day = ShownDate.Date;
        PickedDate ??= day.ToDateTime(TimeOnly.MinValue);
        var cinemaId = SelectedCinema is { Id: > 0 } cinema ? (int?)cinema.Id : null;
        var scheduleTask = Api.ScheduleAsync(day, cinemaId);
        var moviesTask = posters is null ? Api.MoviesAsync("all", null) : null;
        var cinemasTask = Cinemas.Count == 0 ? Api.CinemasAsync() : null;
        await Task.WhenAll(scheduleTask, moviesTask ?? Task.CompletedTask, cinemasTask ?? Task.CompletedTask);
        if (moviesTask is not null)
        {
            var movies = await moviesTask;
            posters = movies.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First().Poster);
        }
        if (cinemasTask is not null && Cinemas.Count == 0)
        {
            Cinemas.Add(new AppCinemaDto(0, "Tất cả rạp"));
            foreach (var option in await cinemasTask) Cinemas.Add(option);
            SelectedCinema = Cinemas[0];
        }
        var list = await scheduleTask;
        Shows.Clear();
        foreach (var s in list) Shows.Add(s);
        var previous = Format;
        Formats = ["Mọi định dạng", .. Shows.Select(s => s.Format).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct().Order()];
        Format = Formats.Contains(previous) ? previous : Formats[0];
        ApplyFilters();
    }

    private void ApplyFilters()
    {
        var matches = CinemaPlanner.Filter(Shows, Api.UtcNow.AddHours(7), Window ?? Windows[0],
            Math.Max(0, Party), Format == Formats[0] ? null : Format).ToList();
        Movies.Clear();
        foreach (var movie in matches.GroupBy(s => (s.MovieId, s.Format)))
        {
            var first = movie.First();
            Movies.Add(new ShowGroup(first.Movie, first.Format, first.MovieId, posters?.GetValueOrDefault(first.MovieId),
                movie.Select(s => new ShowItem(s, $"{s.Cinema} · {s.Room} · Kết thúc {s.EndLocal:HH:mm}", Primary: true)).ToList()));
        }
        IsEmpty = matches.Count == 0;
        ResultSummary = $"{matches.Select(s => s.MovieId).Distinct().Count()} phim  ·  {matches.Count} suất";
    }

    /// <summary>Nút "Xem suất chiếu": tải lịch của ngày trong ô ngày (không nhận ngày đã qua).</summary>
    [RelayCommand]
    private Task ShowAsync()
    {
        var day = PickedDate is { } picked ? DateOnly.FromDateTime(picked) : Api.Today;
        if (day < Api.Today) day = Api.Today;
        ShownDate = DateChoice.For(day, Api.Today);
        PickedDate = day.ToDateTime(TimeOnly.MinValue);
        return Main.RunAsync(LoadAsync);
    }

    [RelayCommand] private Task PickAsync(AppScreeningDto show) => Main.OpenSeatsAsync(show.Id, Party > 0 ? Party : 2);
    [RelayCommand] private Task MovieAsync(ShowGroup group) => Main.OpenMovieAsync(group.MovieId, ShownDate.Date);
}

public sealed record TransactionItem(AppTransactionDto Order)
{
    public string Status => ReceiptViewModel.StatusLabel(Order.Status);
    public string? ActiveCode => Order.Status == "Paid" ? Order.BookingCode : null;
    public string? Deadline => Order.CanRefund && Order.StartLocal is DateTime start
        ? $"Hoàn trước hoặc đúng {start.AddMinutes(-45):HH:mm dd/MM/yyyy}" : null;
    public string Channel => Order.Channel == "POS" ? "Tại quầy" : "Online";
}

public sealed partial class TicketsViewModel(MainViewModel main) : PageViewModel(main)
{
    public ObservableCollection<TransactionItem> Transactions { get; } = [];
    [ObservableProperty] private AppMemberProfileDto? profile;
    [ObservableProperty] private bool isEmpty;

    public override async Task LoadAsync()
    {
        Profile = null;
        Transactions.Clear();
        IsEmpty = false;
        var ct = Main.SessionToken;
        var history = await Api.TransactionsAsync();
        if (ct.IsCancellationRequested) return;
        Profile = history.Profile;
        foreach (var transaction in history.Transactions) Transactions.Add(new TransactionItem(transaction));
        IsEmpty = Transactions.Count == 0;
    }

    [RelayCommand]
    private void Refund(TransactionItem item)
    {
        if (!item.Order.CanRefund || Main.IsBusy || !Transactions.Contains(item)) return;
        var order = item.Order;
        var token = Main.SessionToken;
        var prompt = $"Hoàn đơn {order.OrderCode} · {order.Movie} ({order.StartLocal:HH:mm dd/MM})?\n\n" +
            $"Hoàn toàn bộ {MoneyConverter.Format(order.Amount)} gồm cả combo nếu có. Ghế sẽ được trả lại và mã vé mất hiệu lực. Không thể hoàn tác.";
        Main.Overlay = new ConfirmViewModel(Main, prompt, "Xác nhận hoàn", () => Main.RunAsync(async () =>
        {
            if (token.IsCancellationRequested || Main.Current != this || !Transactions.Contains(item)) return;
            var result = await Api.RefundAsync(order.OrderId);
            if (token.IsCancellationRequested || Main.Current != this) return;
            if (result.Ok) Main.ShowInfo(result.Message ?? "Đã hoàn đơn.");
            else Main.ShowError(result.Message ?? "Chưa xác nhận được hoàn vé. Vui lòng kiểm tra lịch sử.");
            await LoadAsync();
        }));
    }

    [RelayCommand]
    private Task OpenAsync(TransactionItem transaction) =>
        Main.LoadReceiptAsync(transaction.Order.OrderId);
}
