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
        var overrideUrl = Environment.GetEnvironmentVariable("CINEMAPOS_CUSTOMER_API_URL");
        try
        {
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("Api", out var api) && api.TryGetProperty("BaseUrl", out var url) && url.GetString() is { Length: > 0 } u)
                    baseUrl = u;
                if (doc.RootElement.TryGetProperty("Kiosk", out var kiosk) && kiosk.TryGetProperty("FullScreen", out var full))
                    fullScreen = full.GetBoolean();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            MessageBox.Show($"Không đọc được cấu hình. Vui lòng kiểm tra tệp {path}.");
            if (string.IsNullOrWhiteSpace(overrideUrl)) { Shutdown(1); return; }
        }
        var endpoint = CustomerApi.ResolveEndpoint(baseUrl, overrideUrl);
        if (endpoint is null)
        {
            MessageBox.Show("Địa chỉ API không hợp lệ. Kiểm tra CINEMAPOS_CUSTOMER_API_URL hoặc Api.BaseUrl trong appsettings.json.",
                "CinemaHub", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        Api = new CustomerApi(endpoint.AbsoluteUri);
        var main = new MainViewModel(Api);
        var window = new MainWindow { DataContext = main };
        if (fullScreen) window.SetFullScreen(true);
        window.Show();
        _ = main.InitializeAsync();
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Record location for diagnosis without logging customer or payment data.
        System.Diagnostics.Trace.TraceError("{0}\n{1}", e.Exception.GetType().Name, e.Exception.StackTrace);
        if (MainWindow?.DataContext is MainViewModel main)
        {
            main.ShowError(e.Exception is CustomerApiException or System.Net.Http.HttpRequestException
                ? MainViewModel.Describe(e.Exception) : "Đã có lỗi ngoài dự kiến. Vui lòng thử lại.");
            e.Handled = true;
        }
    }
}
