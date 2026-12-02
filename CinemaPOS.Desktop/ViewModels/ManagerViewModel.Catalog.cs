using System.Windows;
using CinemaPOS.Desktop.Views;
using CinemaPOS.Shared.Dtos;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CinemaPOS.Desktop.ViewModels;

public partial class ManagerViewModel
{
    [ObservableProperty] private List<StaffProfile> staffProfiles = [];
    [ObservableProperty] private StaffProfile? selectedProfile;
    [ObservableProperty] private List<CatalogItem> catalogItems = [];
    [ObservableProperty] private CatalogItem? selectedCatalogItem;
    [ObservableProperty] private List<TicketRate> ticketRates = [];
    [ObservableProperty] private TicketRate? selectedTicketRate;

    [RelayCommand]
    private Task LoadStaffCatalogAsync() => TryAsync(async () => StaffProfiles = await _api.GetStaffProfilesAsync());
    [RelayCommand]
    private Task LoadProductCatalogAsync() => TryAsync(async () => CatalogItems = await _api.GetCatalogItemsAsync());
    [RelayCommand]
    private Task LoadPriceCatalogAsync() => TryAsync(async () => TicketRates = await _api.GetTicketRatesAsync());

    [RelayCommand]
    private async Task EditStaffAsync(string? mode)
    {
        var row = mode == "New" ? new StaffProfile(0, "", "", "Nhân viên bán hàng", "", true) : SelectedProfile;
        if (row == null) { Show("Chọn nhân viên cần sửa.", true); return; }
        var dialog = new CatalogEditor(row, _api) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() == true) { await LoadStaffCatalogAsync(); Show("Đã lưu hồ sơ nhân viên."); }
    }

    [RelayCommand]
    private async Task EditProductAsync(string? mode)
    {
        var row = mode == "New" ? new CatalogItem(0, "", "", "Bắp", 0, 0, true, false, "") : SelectedCatalogItem;
        if (row == null) { Show("Chọn sản phẩm cần sửa.", true); return; }
        var dialog = new CatalogEditor(row, _api) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() == true) { await LoadProductCatalogAsync(); Show("Đã lưu sản phẩm."); }
    }

    [RelayCommand]
    private async Task EditPriceAsync()
    {
        if (SelectedTicketRate is not { } row) { Show("Chọn dòng giá vé cần sửa.", true); return; }
        var dialog = new CatalogEditor(row, _api) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() == true) { await LoadPriceCatalogAsync(); Show("Đã lưu giá vé."); }
    }
}
