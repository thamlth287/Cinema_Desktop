using System.Windows;
using System.Windows.Controls;
using CinemaPOS.Customer.ViewModels;

namespace CinemaPOS.Customer.Views;

public partial class TrailerView : UserControl
{
    private bool playing;

    public TrailerView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (DataContext is not TrailerViewModel trailer) return;
            Player.Source = new Uri(trailer.Url);
            Player.Play();
            playing = true;
        };
        // Đóng lớp phủ: dừng phát và giải phóng luồng video
        Unloaded += (_, _) => Player.Close();
    }

    private void Player_MediaOpened(object sender, RoutedEventArgs e) => StatusText.Visibility = Visibility.Collapsed;

    private void Player_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        StatusText.Text = "Không phát được trailer (phim chưa có trailer, máy chủ chưa tạo xong file, hoặc máy thiếu bộ giải mã video).";
        StatusText.Visibility = Visibility.Visible;
        PlayButton.IsEnabled = false;
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        playing = false;
        Player.Stop();
        PlayButton.Content = "▶ Phát";
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (playing) { Player.Pause(); PlayButton.Content = "▶ Tiếp tục"; }
        else { Player.Play(); PlayButton.Content = "⏸ Tạm dừng"; }
        playing = !playing;
    }

    private void Restart_Click(object sender, RoutedEventArgs e)
    {
        Player.Position = TimeSpan.Zero;
        Player.Play();
        playing = true;
        PlayButton.Content = "⏸ Tạm dừng";
    }
}
