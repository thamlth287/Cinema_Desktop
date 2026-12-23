using System.Windows;
using System.Windows.Controls;
using CinemaPOS.Customer.ViewModels;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Customer.Views;

public partial class MemberWindow : Window
{
    private readonly MainViewModel main;
    private readonly int order;
    private string group;
    private MemberDashboard? data;
    private bool busy;
    public int? ShowId { get; private set; }

    public MemberWindow(MainViewModel model, Window owner, string section, int orderId = 0, MemberAction? initial = null)
    {
        Owner = owner;
        main = model;
        group = section;
        order = orderId;
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        foreach (var dictionary in owner.Resources.MergedDictionaries) Resources.MergedDictionaries.Add(dictionary);
        Loaded += async (_, _) => await Send(initial ?? new("Tải lại"));
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape && !busy) Close(); };
        Closing += (_, e) => e.Cancel = busy;
    }

    internal void EndSession()
    {
        busy = false;
        Close();
    }

    private async void Refresh(object sender, RoutedEventArgs e) => await Send(new("Tải lại"));

    private async Task Send(MemberAction request)
    {
        if (busy) return;
        busy = true;
        IsEnabled = false;
        Status.Text = "Đang cập nhật…";
        try
        {
            var result = await main.Api.MemberAsync(request);
            if (!IsVisible || !main.IsMember) return;
            if (!result.Ok || result.Value == null)
            {
                Status.Text = result.Message ?? "Không thể xử lý. Hãy tải lại.";
                return;
            }
            data = result.Value;
            ShowId = data.ShowId;
            Render();
            if (data.Message is { } note)
            {
                var output = new TextBox { Text = note, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Style = StyleOf("WebInput"),
                    Margin = new Thickness(0, 0, 0, 14), Height = double.NaN };
                List.Children.Insert(0, output);
                output.Focus();
                output.SelectAll();
            }
        }
        catch (Exception ex) { Status.Text = MainViewModel.Describe(ex); }
        finally
        {
            IsEnabled = true;
            busy = false;
            if (IsVisible && (ShowId != null || !main.IsMember)) Close();
        }
    }

    private Style StyleOf(string name) => (Style)FindResource(name);
    private Button ActionButton(string text, bool primary, RoutedEventHandler click)
    {
        var button = new Button { Content = text, Style = StyleOf(primary ? "WebPrimary" : "WebButton"), Margin = new Thickness(0, 0, 8, 8) };
        button.Click += click;
        return button;
    }

    private TextBlock Label(string text, bool title = false) => new()
    {
        Text = text, Style = StyleOf(title ? "WebH3" : "WebMutedText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
    };

    private void Render()
    {
        if (data == null) return;
        Summary.Text = data.Summary;
        Tabs.Children.Clear();
        List.Children.Clear();
        Status.Text = "";
        Scroll.ScrollToTop();
        foreach (var tab in new[] { "Điểm thưởng", "Thông báo", "Danh sách chờ", "Thẻ quà tặng", "Chuyển vé", "Hóa đơn", "Hỗ trợ" })
            Tabs.Children.Add(ActionButton(tab, tab == group, (_, _) => { group = tab; Render(); }));
        foreach (var row in data.Rows.Where(r => r.Group == group).OrderByDescending(r => order != 0 && r.Id == order))
        {
            var panel = new StackPanel();
            panel.Children.Add(Label(row.Title, true));
            if (row.Body.Length > 0)
            {
                if (group is "Thẻ quà tặng" or "Điểm thưởng" && (row.Body.StartsWith("GC-") || row.Body.StartsWith("TV")))
                    panel.Children.Add(new TextBox { Text = row.Body, IsReadOnly = true, Style = StyleOf("WebInput"), TextWrapping = TextWrapping.Wrap, Height = double.NaN });
                else panel.Children.Add(Label(row.Body));
            }
            var buttons = new WrapPanel();
            foreach (var action in row.Actions)
                buttons.Children.Add(ActionButton(action, buttons.Children.Count == 0, (_, _) => Edit(row, action)));
            panel.Children.Add(buttons);
            List.Children.Add(new Border { Style = StyleOf("GlassPanel"), Padding = new Thickness(18), Margin = new Thickness(0, 0, 0, 12), Child = panel });
        }
        if (List.Children.Count == 0) List.Children.Add(Label(group switch
        {
            "Danh sách chờ" => "Chọn số ghế tại sơ đồ rồi nhấn Đăng ký chờ ghế.",
            "Chuyển vé" => "Chỉ chuyển đơn online một vé, không kèm bắp nước, trước suất chiếu ít nhất 45 phút.",
            _ => "Chưa có dữ liệu."
        }));
    }

    private void Edit(MemberRow row, string action)
    {
        Scroll.ScrollToTop();
        List.Children.Clear();
        Status.Text = "";
        var fields = new Dictionary<string, TextBox>();
        void Field(string key, string title, bool longText = false)
        {
            List.Children.Add(Label(title));
            var box = new TextBox { Style = StyleOf("WebInput"), MaxLength = 1500, Margin = new Thickness(0, 0, 0, 14),
                AcceptsReturn = longText, Height = longText ? 96 : 44, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            System.Windows.Automation.AutomationProperties.SetName(box, title);
            List.Children.Add(box);
            fields.Add(key, box);
        }
        string Read(string key) => fields.GetValueOrDefault(key)?.Text.Trim() ?? "";
        List.Children.Add(Label(action + " · " + row.Title, true));
        List.Children.Add(Label(row.Body));
        var category = new ComboBox { Style = StyleOf("WebSelect"), Margin = new Thickness(0, 0, 0, 14) };
        void Choose(string[] options)
        {
            category.ItemsSource = options;
            category.SelectedIndex = 0;
            List.Children.Add(category);
        }
        switch (action)
        {
            case "Mua thẻ":
            case "Chuyển vé":
                Field("contact", "Email, số điện thoại hoặc mã thành viên người nhận");
                if (action == "Mua thẻ") Field("text", "Lời nhắn (tùy chọn)");
                break;
            case "Kích hoạt": Field("text", "Mã kích hoạt"); break;
            case "Yêu cầu VAT":
                Choose(["Cá nhân", "Doanh nghiệp"]);
                Field("name", "Tên người mua hoặc doanh nghiệp");
                Field("tax", "Mã số thuế (bắt buộc với doanh nghiệp)");
                Field("address", "Địa chỉ");
                Field("contact", "Email nhận hóa đơn");
                List.Children.Add(Label("Đây là yêu cầu xuất hóa đơn. Rạp chưa kết nối nhà cung cấp hóa đơn điện tử."));
                break;
            case "Hỗ trợ":
            case "Đồ thất lạc":
                if (action == "Hỗ trợ") Choose(["Đặt vé", "Thanh toán", "Không nhận được vé", "Mã QR", "Phòng chiếu", "Bắp nước", "Nhân viên", "Khác"]);
                else Field("category", "Loại đồ vật");
                Field("name", action == "Hỗ trợ" ? "Tiêu đề" : "Tên đồ vật");
                Field("text", "Mô tả chi tiết", true);
                Field("address", action == "Hỗ trợ" ? "Mã đơn hoặc suất chiếu (tùy chọn)" : "Rạp, phòng, ngày giờ chiếu và ghế");
                Field("contact", "Thông tin liên hệ");
                break;
            case "Bổ sung":
            case "Đánh giá": Field("text", "Nội dung", true); break;
        }
        var id = Guid.NewGuid();
        var buttons = new WrapPanel();
        buttons.Children.Add(ActionButton(action == "Mua thẻ" ? "Thanh toán mô phỏng" : "Xác nhận", true, async (_, _) =>
        {
            var request = new MemberAction(action, row.Id, Read("text"), Read("contact"), Read("name"), Read("address"), Read("tax"),
                Category: category.SelectedItem as string ?? Read("category"), RequestId: id);
            if (action is "Chuyển vé" or "Mua thẻ")
            {
                try
                {
                    var recipient = await main.Api.MemberAsync(request with { Action = "Người nhận" });
                    if (!recipient.Ok || recipient.Value?.Message is not string name) { Status.Text = recipient.Message; return; }
                    if (!IsVisible || MessageBox.Show(this, $"{row.Title}\nNgười nhận · {name}", action, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                    request = request with { Name = name[(name.LastIndexOf('(') + 1)..^1] };
                }
                catch (Exception ex) { Status.Text = MainViewModel.Describe(ex); return; }
            }
            if (action == "Yêu cầu VAT" && MessageBox.Show(this,
                $"{row.Body}\n{request.Category} · {request.Name} · {request.Tax}\n{request.Address}\n{request.Contact}", "Kiểm tra thông tin",
                MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            await Send(request);
        }));
        buttons.Children.Add(ActionButton("Quay lại", false, (_, _) => Render()));
        List.Children.Add(buttons);
    }
}
