using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using CinemaPOS.Customer.Services;
using CinemaPOS.Customer.ViewModels;

namespace CinemaPOS.Customer;

public partial class App : Application
{
    public static CustomerApi Api { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        string baseUrl = "http://localhost:5298/";
        bool fullScreen = false;
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (File.Exists(path))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("Api", out var api) && api.TryGetProperty("BaseUrl", out var url) && url.GetString() is { Length: > 0 } u)
                baseUrl = u;
            if (doc.RootElement.TryGetProperty("Kiosk", out var kiosk) && kiosk.TryGetProperty("FullScreen", out var full))
                fullScreen = full.ValueKind == JsonValueKind.True;
        }
        Api = new CustomerApi(baseUrl);
        var main = new MainViewModel(Api);
        var window = new MainWindow { DataContext = main };
        if (fullScreen) window.SetFullScreen(true);
        window.Show();
        _ = main.InitializeAsync();
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Lỗi ngoài dự kiến không làm tắt app kiosk: báo khách và quay về trang chủ
        if (MainWindow?.DataContext is MainViewModel main)
        {
            main.ShowError(e.Exception is CustomerApiException or System.Net.Http.HttpRequestException
                ? MainViewModel.Describe(e.Exception) : "Đã có lỗi ngoài dự kiến. Vui lòng thử lại.");
            e.Handled = true;
        }
    }
}
