using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Desktop.ViewModels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CinemaPOS.Desktop;

public partial class App : Application
{
    private IHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Định dạng số/tiền/ngày theo tiếng Việt: 75.000 đ, 30/11/2026
        var vi = new CultureInfo("vi-VN");
        CultureInfo.DefaultThreadCurrentCulture = vi;
        CultureInfo.DefaultThreadCurrentUICulture = vi;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(vi.IetfLanguageTag)));
        // Run/Span (vd. số tiền trong biểu đồ so sánh khu vực) là FrameworkContentElement, cần gán riêng
        FrameworkContentElement.LanguageProperty.OverrideMetadata(typeof(System.Windows.Documents.TextElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(vi.IetfLanguageTag)));

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory,   // đọc appsettings.json cạnh file .exe
            Args = e.Args,                                // cho phép ghi đè, vd: --Pos:TerminalCode=POS-02
        });

        // Gộp mục Api + Pos trong appsettings.json thành 1 đối tượng cấu hình
        var settings = new PosSettings
        {
            ApiBaseUrl = builder.Configuration["Api:BaseUrl"] ?? "http://localhost:5298/",
            CinemaId = builder.Configuration.GetValue("Pos:CinemaId", 1),
            TerminalCode = builder.Configuration["Pos:TerminalCode"] ?? "POS-01",
        };

        // Đăng ký service (Dependency Injection)
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton<ApiClient>();
        builder.Services.AddSingleton<SessionStore>();
        builder.Services.AddSingleton<ShellViewModel>();
        builder.Services.AddTransient<LoginViewModel>();
        builder.Services.AddTransient<ShowtimeListViewModel>();
        builder.Services.AddTransient<SeatMapViewModel>();
        builder.Services.AddTransient<CartViewModel>();
        builder.Services.AddTransient<ConcessionViewModel>();
        builder.Services.AddTransient<ManagerViewModel>();
        builder.Services.AddTransient<RegionViewModel>();
        builder.Services.AddTransient<MainWindow>();

        _host = builder.Build();

        var window = _host.Services.GetRequiredService<MainWindow>();
        window.Show();   // Shell tự mở màn hình đăng nhập
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        base.OnExit(e);
    }
}
