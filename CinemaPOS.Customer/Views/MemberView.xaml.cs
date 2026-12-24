using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Controls.Primitives;
using System.Windows;
using System.Windows.Controls;
using CinemaPOS.Customer.ViewModels;
using CinemaPOS.Shared.Dtos;

namespace CinemaPOS.Customer.Views;

public partial class MemberView : UserControl
{
    private MemberPageViewModel Page => (MemberPageViewModel)DataContext;
    private MainViewModel main => Page.Host;
    private string group { get => Page.Group; set => Page.Group = value; }
    private MemberDashboard? data;
    private bool busy;
    private int revision;

    public MemberView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (Page.Pending is { } pending)
            {
                Summary.Text = "Danh sách chờ";
                List.Children.Clear();
                List.Children.Add(Label(pending.Text, true));
                List.Children.Add(ActionButton("Xác nhận chờ ghế", true, async (_, _) => await Send(pending)));
                List.Children.Add(ActionButton("Quay lại", false, (_, _) => main.BackCommand.Execute(null)));
            }
            else await Send(new("Tải lại"));
        };
        Unloaded += (_, _) => revision++;
    }

    private async void Refresh(object sender, RoutedEventArgs e) => await Send(new("Tải lại"));

    private async Task Send(MemberAction request)
    {
        if (busy) return;
        var page = Page;
        var current = ++revision;
        busy = true;
        IsEnabled = false;
        Status.Text = "Đang cập nhật…";
        try
        {
            var result = await main.Api.MemberAsync(request);
            if (current != revision || !IsVisible || !page.Host.IsMember || page.Host.Current != page) return;
            if (!result.Ok || result.Value == null)
            {
                Status.Text = result.Message ?? "Không thể xử lý. Hãy tải lại.";
                return;
            }
            data = result.Value;
            page.Pending = null;
            if (data.ShowId is int show)
            {
                await page.Host.OpenSeatsAsync(show);
                return;
            }
            Render();
            if (data.Message is { } note)
            {
                var output = new TextBox { Text = note, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Style = StyleOf("WebInput"),
                    Margin = new Thickness(0, 0, 0, 14), Height = double.NaN };
                List.Children.Insert(0, output);
                List.Children.Insert(0, Label("Kết quả giao dịch", true));
            }
        }
        catch (Exception ex) { Status.Text = MainViewModel.Describe(ex); }
        finally
        {
            IsEnabled = true;
            busy = false;

        }
    }

    private Style StyleOf(string name) => (Style)FindResource(name);
    private Button ActionButton(string text, bool primary, RoutedEventHandler click)
    {
        var button = new Button { Content = text, Style = StyleOf(primary ? "WebPrimary" : "WebButton"), Margin = new Thickness(0, 0, 8, 8) };
        button.Click += click;
        return button;
    }

    // The dashboard sends preformatted text. Only localize grouped amounts with an explicit unit.
    private static string Display(string text) => Regex.Replace(text,
        @"(?<![\w.,])\d{1,3}(?:,\d{3})+(?=\s+(?:đ|điểm)\b)", m => m.Value.Replace(',', '.'));

    private static double? Amount(string text)
    {
        var match = Regex.Match(text, @"([\d.,]+)\s+đ\b");
        return match.Success && double.TryParse(match.Groups[1].Value.Replace(",", "").Replace(".", ""),
            NumberStyles.None, CultureInfo.InvariantCulture, out double value) ? value : null;
    }

    private void TierCard(StackPanel panel, MemberRow row, string summary)
    {
        var parts = Display(summary).Split('·', StringSplitOptions.TrimEntries);
        if (parts.Length >= 4)
        {
            var badge = Label(parts[^3] + "   ·   " + parts[^2], true);
            badge.FontSize = 25;
            badge.SetResourceReference(TextBlock.ForegroundProperty, "WebBlue");
            panel.Children.Insert(0, badge);
        }
        if (Amount(row.Title) is not double spent) return;
        var gap = Amount(row.Body);
        if (gap == null && !summary.Contains("Kim cương")) return;
        var progress = new ProgressBar { Height = 8, Minimum = 0, Maximum = Math.Max(1, spent + (gap ?? 0)),
            Value = spent, Margin = new Thickness(0,6,0,14), BorderThickness = new Thickness(0) };
        progress.SetResourceReference(ProgressBar.ForegroundProperty, "WebBlue");
        progress.SetResourceReference(ProgressBar.BackgroundProperty, "Line");
        System.Windows.Automation.AutomationProperties.SetName(progress, "Chi tiêu đến mốc hạng tiếp theo");
        panel.Children.Add(progress);
    }

    private TextBlock Label(string text, bool title = false) => new()
    {
        Text = Display(text), Style = StyleOf(title ? "WebH3" : "WebMutedText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12)
    };

    private void Render()
    {
        if (data == null) return;
        Summary.Text = Display(data.Summary);
        Tabs.Children.Clear();
        List.Children.Clear();
        Status.Text = "";
        Scroll.ScrollToTop();
        foreach (var tab in new[] { "Điểm thưởng", "Thông báo", "Danh sách chờ", "Thẻ quà tặng", "Chuyển vé", "Hóa đơn", "Hỗ trợ" })
        {
            var button = ActionButton(tab, false, (_, _) => { group = tab; Render(); });
            button.Style = StyleOf("SectionTab");
            button.Tag = tab == group ? "selected" : null;
            button.Margin = new Thickness(0,0,8,8);
            Tabs.Children.Add(button);
        }
        var rows = data.Rows.Where(r => r.Group == group)
            .OrderByDescending(r => Page.Order != 0 && r.Id == Page.Order);
        foreach (var section in rows.GroupBy(r => r.Section switch
        {
            "" when r.Actions.Contains("Yêu cầu VAT") || r.Actions.Contains("Chuyển vé") => "Đơn đủ điều kiện",
            "" => group,
            _ => r.Section
        }).OrderBy(s => s.Key switch
        {
            "Hạng thành viên" => -2,
            "Đổi điểm lấy ưu đãi" => -1,
            "Mã có thể dùng" or "Hộp thư" or "Thẻ đã nhận" => 0,
            "Chưa đọc" or "Kích hoạt thẻ" => 1,
            "Mã đã dùng hoặc không còn hiệu lực" or "Đã đọc" => 3,
            "Lịch sử điểm" => 4,
            _ => 2
        }))
        {
            var heading = Label(section.Key + (section.Count() > 1 ? $"   ·   {section.Count()}" : ""), true);
            heading.Margin = new Thickness(0, 14, 0, 10);
            bool tiles = section.Key is "Đổi điểm lấy ưu đãi" or "Chọn mệnh giá gửi tặng";
            Panel container = new StackPanel();
            if (tiles || section.Key == "Hạn sử dụng điểm")
            {
                var grid = new UniformGrid { Columns = 3 };
                grid.SizeChanged += (_, e) => grid.Columns = e.NewSize.Width >= 850 ? 3 : e.NewSize.Width >= 560 ? 2 : 1;
                container = grid;
            }
            if (section.Key is "Mã đã dùng hoặc không còn hiệu lực" or "Đã đọc" or "Lịch sử điểm" or "Thẻ đã gửi")
            {
                var archive = new Expander { Header = heading, Content = container, Margin = new Thickness(0, 4, 0, 8) };
                archive.SetResourceReference(ForegroundProperty, "WebText");
                List.Children.Add(archive);
            }
            else
            {
                List.Children.Add(heading);
                List.Children.Add(container);
            }
            foreach (var row in section)
            {
                var layout = new DockPanel();
                var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                foreach (var action in row.Actions)
                {
                    if (action is "Đã đọc" or "Đọc tất cả")
                        buttons.Children.Add(ActionButton(action == "Đã đọc" ? "Đánh dấu đã đọc" : action, false,
                            async (_, _) => await Send(new(action, row.Id))));
                    else buttons.Children.Add(ActionButton(action, buttons.Children.Count == 0 && action != "Ẩn", (_, _) => Edit(row, action)));
                }
                DockPanel.SetDock(buttons, tiles ? Dock.Bottom : Dock.Right);
                if (!tiles && buttons.Children.Count > 0)
                    layout.SizeChanged += (_, e) => DockPanel.SetDock(buttons, e.NewSize.Width < 560 ? Dock.Bottom : Dock.Right);
                layout.Children.Add(buttons);
                var copy = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                layout.Children.Add(copy);
                if (row.Title != section.Key)
                {
                    var title = Label(row.Title, true);
                    title.FontSize = tiles ? 21 : 16;
                    copy.Children.Add(title);
                }
                if (section.Key == "Hạng thành viên") TierCard(copy, row, data.Summary);
                if (row.Body.Length > 0)
                {
                    var lines = row.Body.Split('\n');
                    if (row.WalletCode != null)
                        copy.Children.Add(new TextBox { Text = row.WalletCode, IsReadOnly = true,
                            Style = StyleOf("WebInput"), Margin = new Thickness(0,0,0,8) });
                    else copy.Children.Add(Label(lines[0], row.Title == "Chưa đọc"));
                    foreach (var line in lines.Skip(1)) copy.Children.Add(Label(line));
                }
                if (section.Key == "Đổi điểm lấy ưu đãi" && row.Actions.Length == 0)
                    buttons.Children.Add(new Button { IsEnabled = false, Style = StyleOf("WebButton"),
                        Content = "Chưa đủ điểm", Margin = new Thickness(0,0,8,8) });
                if (tiles)
                {
                    var rule = new System.Windows.Shapes.Line { X2 = 1, Stretch = System.Windows.Media.Stretch.Fill,
                        StrokeDashArray = new System.Windows.Media.DoubleCollection { 3,3 }, Height = 1,
                        Margin = new Thickness(0,4,0,14) };
                    rule.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Line");
                    copy.Children.Add(rule);
                }
                var card = new Border { Style = StyleOf("GlassCard"), Padding = new Thickness(20,18,16,12),
                    Margin = new Thickness(0,0,10,10), Child = layout };
                if (section.Key == "Hạn sử dụng điểm")
                {
                    card.SetResourceReference(Border.BackgroundProperty, "Soft");
                    card.BorderThickness = new Thickness(0);
                }
                if (row.WalletCode != null || row.Title == "Chưa đọc")
                {
                    card.SetResourceReference(Border.BorderBrushProperty, "WebBlue");
                    card.BorderThickness = new Thickness(3,1,1,1);
                }
                container.Children.Add(card);
            }
        }
        if (List.Children.Count == 0) List.Children.Add(Label(group switch
        {
            "Danh sách chờ" => "Chọn số ghế tại sơ đồ rồi nhấn Đăng ký chờ ghế.",
            "Chuyển vé" => "Chỉ chuyển đơn online một vé, không kèm bắp nước, trước suất chiếu ít nhất 45 phút.",
            "Thông báo" => "Bạn chưa có thông báo nào.",
            "Hóa đơn" => "Các đơn đã thanh toán có thể yêu cầu hóa đơn sẽ hiển thị tại đây.",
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
        void Review(MemberAction request, string summary)
        {
            var form = List.Children.Cast<UIElement>().ToArray();
            List.Children.Clear();
            Scroll.ScrollToTop();
            List.Children.Add(Label(row.Title, true));
            List.Children.Add(Label(row.Body));
            List.Children.Add(Label(summary, true));
            List.Children.Add(ActionButton("Xác nhận " + action.ToLowerInvariant(), true, async (_, _) => await Send(request)));
            List.Children.Add(ActionButton("Sửa thông tin", false, (_, _) =>
            {
                List.Children.Clear();
                foreach (var element in form) List.Children.Add(element);
            }));
        }
        var id = Guid.NewGuid();
        var buttons = new WrapPanel();
        buttons.Children.Add(ActionButton(action is "Mua thẻ" or "Chuyển vé" or "Yêu cầu VAT" ? "Kiểm tra thông tin" : "Xác nhận", true, async (_, _) =>
        {
            var request = new MemberAction(action, row.Id, Read("text"), Read("contact"), Read("name"), Read("address"), Read("tax"),
                Category: category.SelectedItem as string ?? Read("category"), RequestId: id);
            if (action is "Chuyển vé" or "Mua thẻ")
            {
                try
                {
                    buttons.IsEnabled = false;
                    var version = revision;
                    var recipient = await main.Api.MemberAsync(request with { Action = "Người nhận" });
                    if (version != revision || !IsVisible || !main.IsMember || buttons.Parent == null) return;
                    if (!recipient.Ok || recipient.Value?.Message is not string name) { Status.Text = recipient.Message; return; }
                    request = request with { Name = name[(name.LastIndexOf('(') + 1)..^1] };
                    Review(request, $"Người nhận · {name}");
                    return;
                }
                catch (Exception ex) { Status.Text = MainViewModel.Describe(ex); return; }
                finally { buttons.IsEnabled = true; }
            }
            if (action == "Yêu cầu VAT")
            {
                Review(request, $"{request.Category} · {request.Name} · {request.Tax}\n{request.Address}\n{request.Contact}");
                return;
            }
            await Send(request);
        }));
        buttons.Children.Add(ActionButton("Quay lại", false, (_, _) => Render()));
        List.Children.Add(buttons);
    }
}
