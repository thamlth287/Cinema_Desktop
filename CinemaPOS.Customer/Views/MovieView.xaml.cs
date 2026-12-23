using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CinemaPOS.Customer.ViewModels;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Customer.Views;

public partial class MovieView : UserControl
{
    public MovieView()
    {
        InitializeComponent();
        _ = new CinemaMotion(PosterFrame, Media);
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is MovieViewModel old) old.PropertyChanged -= OnViewModelChanged;
        if (e.NewValue is MovieViewModel vm) vm.PropertyChanged += OnViewModelChanged;
    }

    // Mở từ nút "Đặt vé" (trang chủ): tải xong thì cuộn tới phần Lịch chiếu
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MovieViewModel.Detail) || sender is not MovieViewModel { FocusSchedule: true } vm || vm.Detail is null) return;
        vm.FocusSchedule = false;
        Dispatcher.BeginInvoke(ScrollToSchedule, DispatcherPriority.Loaded);
    }

    private void Book_Click(object sender, RoutedEventArgs e) => ScrollToSchedule();

    private void ScrollToSchedule()
    {
        if (!ScheduleAnchor.IsVisible) return;
        var top = ScheduleAnchor.TransformToAncestor(Scroller).Transform(new Point(0, 0)).Y;
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset + top - 12);
    }

    private void ArrangeMovie(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        bool compact = e.NewSize.Width < 820;
        CopyColumn.Width = compact ? new GridLength(0) : new GridLength(5, GridUnitType.Star);
        Grid.SetColumn(Synopsis, compact ? 1 : 0);
        Grid.SetRow(Synopsis, compact ? 1 : 0);
        Synopsis.Margin = compact ? new Thickness(0, 22, 0, 0) : new Thickness(12, 12, 32, 12);
    }

    private void FilmChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not AppMovieDto movie) return;
        var mood = MovieAtmosphere.Classify(movie.Genre);
        Atmosphere.Background = MovieAtmosphere.Draw(movie, mood);
        PosterFrame.BorderBrush = new SolidColorBrush(GalaxyTokens.Accent(mood));
        PosterFrame.CornerRadius = new CornerRadius(mood switch
        {
            FilmMood.Family => 24,
            FilmMood.Action => 5,
            _ => 14
        });
        FilmTitle.FontWeight = mood == FilmMood.Romance ? FontWeights.Normal : FontWeights.SemiBold;
    }
}
