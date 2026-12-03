using System.Collections.ObjectModel;
using System.Net.Http;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

// Một rạp trên bảng + thanh biểu đồ doanh thu
public class RegionCinemaRow(RegionCinemaDto c, decimal max)
{
    public RegionCinemaDto Cinema { get; } = c;
    public string DemoLabel => Cinema.IsDemo ? "DỮ LIỆU DEMO" : "";
    public string Manager => Cinema.ManagerName is null ? "—" : $"{Cinema.ManagerName} · {Cinema.ManagerPhone}";
    // Độ dài thanh (0–400 px) tỉ lệ với doanh thu thuần
    public double BarWidth => max <= 0 ? 0 : (double)(Math.Max(0, Cinema.NetRevenue) / max) * 400;
    public double TicketBarWidth => max <= 0 ? 0 : Math.Clamp((double)(Cinema.TicketRevenue / max) * 400, 0, BarWidth);
}

// Giao diện Quản lý khu vực (mục 5 spec) — chỉ xem
public partial class RegionViewModel(ApiClient api) : ObservableObject
{
    public AnalystViewModel Analyst { get; } = new(api);
    public ObservableCollection<RegionCinemaRow> Cinemas { get; } = new();
    public ObservableCollection<RegionReviewStatDto> ReviewStats { get; } = new();

    [ObservableProperty] private DateTime fromDate = BusinessDay.Today.AddDays(-6);
    [ObservableProperty] private DateTime toDate = BusinessDay.Today;
    [ObservableProperty] private RegionOverviewDto? overview;
    [ObservableProperty] private string? errorMessage;

    [RelayCommand]
    public async Task LoadAsync()
    {
        ErrorMessage = null;
        try
        {
            Overview = await api.GetRegionOverviewAsync(FromDate, ToDate);
            var max = Overview.Cinemas.Select(c => c.NetRevenue).DefaultIfEmpty(0).Max();
            Cinemas.Clear();
            foreach (var c in Overview.Cinemas.OrderByDescending(c => c.NetRevenue)) Cinemas.Add(new RegionCinemaRow(c, max));
            var stats = await api.GetRegionReviewStatsAsync(FromDate, ToDate);
            ReviewStats.Clear();
            foreach (var s in stats) ReviewStats.Add(s);
        }
        catch (ApiException ex) { ErrorMessage = ex.Message; }
        catch (HttpRequestException) { ErrorMessage = "Không kết nối được API."; }
    }

    [RelayCommand]
    private Task QuickRange(string days)
    {
        var today = BusinessDay.Today;
        ToDate = today;
        FromDate = days == "month" ? new DateTime(today.Year, today.Month, 1)
                                   : today.AddDays(-(int.Parse(days) - 1));
        return LoadAsync();
    }
}
