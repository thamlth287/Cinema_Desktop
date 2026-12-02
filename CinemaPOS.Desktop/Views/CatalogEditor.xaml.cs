using System.Globalization;
using System.Net.Http;
using System.Windows;
using CinemaPOS.Desktop.Services;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Desktop.Views;

public partial class CatalogEditor : Window
{
    private readonly Func<Task> save;

    public CatalogEditor(StaffProfile row, ApiClient api)
    {
        InitializeComponent();
        Title = row.Id == 0 ? "Thêm nhân viên" : "Sửa hồ sơ nhân viên";
        SetIdentity(row.Id, row.Code, row.FullName, row.IsActive, "Tài khoản đang hoạt động");
        StaffFields.Visibility = Visibility.Visible;
        JobTitle.Text = row.JobTitle;
        Phone.Text = row.Phone;
        PasswordHint.Text = row.Id == 0 ? "Mật khẩu mới cần ít nhất 8 ký tự." : "Để trống để giữ mật khẩu hiện tại.";
        save = () => api.SaveStaffAsync(row.Id, new(new(row.Id, Code.Text, ItemName.Text, JobTitle.Text, Phone.Text,
            Active.IsChecked == true), Password.Password));
    }

    public CatalogEditor(CatalogItem row, ApiClient api)
    {
        InitializeComponent();
        Title = row.Id == 0 ? "Thêm sản phẩm" : "Sửa sản phẩm";
        SetIdentity(row.Id, row.Code, row.Name, row.IsVisible, "Hiển thị tại quầy");
        ProductFields.Visibility = PriceFields.Visibility = Visibility.Visible;
        Category.ItemsSource = row.IsCombo ? new[] { "Combo" } : new[] { "Bắp", "Nước", "Snack", "Quà" };
        Category.SelectedItem = row.Category;
        Quantity.Text = row.Available.ToString();
        Quantity.IsReadOnly = row.IsCombo;
        Recipe.Text = row.IsCombo ? "Tồn tính theo thành phần: " + row.Components : "";
        Price.Text = row.Price.ToString("0");
        save = () =>
        {
            if (!int.TryParse(Quantity.Text, out var qty) || qty < 0) throw new FormatException("Nhập số lượng tồn nguyên từ 0 trở lên.");
            return api.SaveCatalogItemAsync(row.Id, new(Code.Text, ItemName.Text, Category.SelectedItem as string ?? "",
                ReadPrice(), Active.IsChecked == true, row.IsCombo || qty == row.Available ? null : qty, row.Available));
        };
    }

    public CatalogEditor(TicketRate row, ApiClient api)
    {
        InitializeComponent();
        Title = "Sửa giá vé";
        PriceFields.Visibility = Visibility.Visible;
        RateDescription.Text = $"{row.TicketName} · {row.SeatType} · {row.DayLabel}";
        Price.Text = row.Price?.ToString("0");
        save = () => api.SaveTicketRateAsync(row with { Price = ReadPrice() });
    }

    private decimal ReadPrice() => decimal.TryParse(Price.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
        ? value : throw new FormatException("Nhập giá VND bằng số nguyên, ví dụ 75000.");

    private void SetIdentity(int id, string code, string name, bool active, string label)
    {
        IdentityFields.Visibility = Active.Visibility = Visibility.Visible;
        Code.Text = code;
        Code.IsReadOnly = id != 0;
        ItemName.Text = name;
        Active.IsChecked = active;
        Active.Content = label;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        IsEnabled = false;
        try { await save(); DialogResult = true; }
        catch (Exception ex) when (ex is ApiException or FormatException or HttpRequestException or TaskCanceledException)
        { Error.Text = ex.Message; }
        finally { IsEnabled = true; }
    }
}
