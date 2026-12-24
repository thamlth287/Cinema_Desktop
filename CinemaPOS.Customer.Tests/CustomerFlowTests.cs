using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using CinemaPOS.Customer.Services;
using CinemaPOS.Customer.ViewModels;
using CinemaPOS.Shared;
using CinemaPOS.Shared.Dtos;
using Xunit;

namespace CinemaPOS.Customer.Tests;

public class CustomerFlowTests
{
    private sealed class Responses : HttpMessageHandler
    {
        public Queue<Task<HttpResponseMessage>> Replies { get; } = new();
        public List<string> Bodies { get; } = [];
        public void Add(object body, HttpStatusCode status = HttpStatusCode.OK) =>
            Replies.Enqueue(Task.FromResult(new HttpResponseMessage(status) { Content = JsonContent.Create(body) }));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Content != null) Bodies.Add(await request.Content.ReadAsStringAsync(ct));
            return await Replies.Dequeue().WaitAsync(ct);
        }
    }

    private readonly Responses responses = new();
    private MainViewModel Main() => new(new CustomerApi("https://cinema.test/", responses, System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString())));
    private static CustomerSessionDto Session(bool member) => new(member, member, member ? "A" : null, "test");
    private static AppQuoteDto Quote(string token) => new(1, [new("A1", "Adult", 100)], [], [], 0, 100,
        token, null, PaymentMethods.QR, null, DateTime.UtcNow.AddMinutes(5));

    [Fact]
    public async Task WalletSelectionRequotesAndCanBeRemoved()
    {
        var main = Main();
        responses.Add(Session(true));
        await main.Api.RefreshSessionAsync();
        main.IsMember = true;
        var checkout = new CheckoutViewModel(main, 1, null);
        var initial = Quote("initial") with { Wallet = [new("TVTEST", "Ưu đãi")] };
        responses.Add(initial);
        await checkout.LoadAsync();
        responses.Add(initial with { BenefitCode = "TVTEST", Total = 75, Discount = 25 });
        await checkout.UseWalletCommand.ExecuteAsync(Assert.Single(checkout.Wallet));
        Assert.Contains("TVTEST", responses.Bodies.Last());
        Assert.Equal(75m, checkout.Total);
        responses.Add(initial);
        await checkout.RemoveCodeCommand.ExecuteAsync(null);
        Assert.DoesNotContain("TVTEST", responses.Bodies.Last());
        Assert.Equal(100m, checkout.Total);
        checkout.Leave();
    }

    [Fact]
    public async Task IdleSessionWarnsThenLogsOut()
    {
        var main = Main();
        responses.Add(Session(true));
        await main.Api.RefreshSessionAsync();
        main.CheckIdle(TimeSpan.FromSeconds(270));
        Assert.True(main.IdleWarning);
        main.CheckIdle(TimeSpan.Zero);
        Assert.False(main.IdleWarning);
        responses.Add(new { });
        responses.Add(Session(false));
        responses.Add(Array.Empty<AppMovieDto>());
        main.CheckIdle(TimeSpan.FromMinutes(5));
        await main.RetryLogoutCommand.ExecutionTask!;
        Assert.False(main.Api.Session!.SignedIn);
    }

    [Fact]
    public async Task LoginReconcilesPaidOrderWithoutPostingAgain()
    {
        var dir = System.IO.Directory.CreateTempSubdirectory();
        var id = new string('a', 64);
        var previous = new CustomerApi("https://cinema.test/", responses, dir.FullName);
        previous.MarkPendingPayment(id);
        var main = new MainViewModel(new CustomerApi("https://cinema.test/", responses, dir.FullName));
        responses.Add(Session(true));
        await main.Api.RefreshSessionAsync();
        responses.Add(new AppTransactionHistoryDto(null, [new(1, "A", null, default, 100, "Paid", "", "", null, null, id)]));
        responses.Add(new AppReceiptDto(1, "ABC", true, null));
        await main.SignedInAsync("OK");
        Assert.IsType<ReceiptViewModel>(main.Current);
        Assert.Empty(responses.Bodies);
        Assert.False(previous.HasPendingPayments());
        dir.Delete();
    }

    [Fact]
    public async Task StopCancelsEvenBeforeGuestSessionStarts()
    {
        var main = Main();
        responses.Replies.Enqueue(new TaskCompletionSource<HttpResponseMessage>().Task);
        responses.Add(new { progress = (object?)null });
        var waiting = main.Chat.SendAsync("hello");
        main.Chat.StopCommand.Execute(null);
        await waiting.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(main.Chat.IsSending);
        Assert.Empty(responses.Bodies);
    }

    [Fact]
    public async Task ReopenedChatUsesLiveHoldState()
    {
        var main = Main();
        var old = new ChatMessageView(1, "hold", "A1", null, null, new(null, null, 1, "A1", null, "seats_held"));
        responses.Add(new { signedIn = true, messages = new[] { old } });
        responses.Add(new { progress = (object?)null });
        Assert.True(await main.Chat.OpenAsync());
        Assert.Null(main.Chat.Progress);
    }

    [Fact]
    public async Task StoppingChatCancelsWaitWithoutRepeatingAction()
    {
        var main = Main();
        responses.Add(Session(true));
        await main.Api.RefreshSessionAsync();
        responses.Replies.Enqueue(new TaskCompletionSource<HttpResponseMessage>().Task);
        responses.Add(new { progress = (object?)null });
        var waiting = main.Chat.SendAsync("hold");
        Assert.True(main.Chat.IsSending);
        main.Chat.StopCommand.Execute(null);
        await waiting.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(main.Chat.IsSending);
        Assert.Contains("Đã dừng", main.Chat.Turns.Single().Answer);
        Assert.Single(responses.Bodies);
    }

    [Fact]
    public async Task DisconnectedChatDoesNotReplayOrLeaveSendingLocked()
    {
        var main = Main();
        responses.Add(Session(true));
        await main.Api.RefreshSessionAsync();
        responses.Replies.Enqueue(Task.FromException<HttpResponseMessage>(new System.IO.IOException()));
        responses.Add(new { progress = (object?)null });
        await main.Chat.SendAsync("hold");
        Assert.True(main.Chat.Turns.Single().IsError);
        Assert.False(main.Chat.IsSending);
        Assert.Single(responses.Bodies);
    }

    [Fact]
    public async Task BrokenChatDiscardsCardsAndInvalidatesOldActions()
    {
        var main = Main();
        responses.Add(Session(true));
        await main.Api.RefreshSessionAsync();
        var old = new ChatTurn("old");
        var action = new ChatActionView("A", "ask", "A");
        old.Fill(new(1, "old", "", [new("film", [new("A", null, null, null, null, null, [action])], null)], [action], null));
        main.Chat.Turns.Add(old);
        responses.Replies.Enqueue(Task.FromResult(new HttpResponseMessage { Content = new StringContent(
            "{\"type\":\"cards\",\"blocks\":[{\"type\":\"film\",\"cards\":[]}]}\n{\"type\":") }));
        responses.Add(new { progress = new ChatProgressView(null, null, 1, "A1", null, "seats_held") });
        await main.Chat.SendAsync("hold");
        Assert.Equal("A1", main.Chat.Progress?.Seats);
        Assert.Empty(old.Actions);
        Assert.Null(old.Blocks.Single().Cards.Single().Actions);
        Assert.True(main.Chat.Turns.Last().IsError);
        Assert.Empty(main.Chat.Turns.Last().Blocks);
        Assert.Single(responses.Bodies);
    }

    [Fact]
    public async Task MovieCacheEvictsOldestAndClockUsesServerDate()
    {
        var api = Main().Api;
        var date = DateTimeOffset.UtcNow.AddMinutes(-2);
        for (int i = 0; i < 65; i++)
        {
            var response = new HttpResponseMessage { Content = JsonContent.Create(Array.Empty<AppMovieDto>()) };
            response.Headers.Date = date;
            responses.Replies.Enqueue(Task.FromResult(response));
            await api.MoviesAsync("now", i.ToString());
        }
        Assert.InRange((api.UtcNow - date.UtcDateTime).TotalSeconds, -1, 5);
        responses.Add(Array.Empty<AppMovieDto>());
        await api.MoviesAsync("now", "0");
        Assert.Empty(responses.Replies);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AccountCannotCloseWhileLoginIsPending(bool accepted)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    var main = Main();
                    main.AccountCommand.Execute(null);
                    var account = Assert.IsType<AccountViewModel>(main.Overlay);
                    account.LoginCode = "A";
                    var late = new TaskCompletionSource<HttpResponseMessage>();
                    responses.Replies.Enqueue(late.Task);
                    responses.Add(Session(accepted));
                    var login = account.LoginAsync("test");
                    main.CloseOverlayCommand.Execute(null);
                    Assert.Same(account, main.Overlay);
                    main.CloseOverlay();
                    Assert.Same(account, main.Overlay);
                    late.SetResult(new(accepted ? HttpStatusCode.OK : HttpStatusCode.Forbidden)
                        { Content = JsonContent.Create(new { message = "result" }) });
                    await login;
                    Assert.Equal(accepted, main.IsMember);
                    if (!accepted)
                    {
                        Assert.Same(account, main.Overlay);
                        main.CloseOverlay();
                    }
                    Assert.Null(main.Overlay);
                    done.SetResult();
                }
                catch (Exception ex) { done.SetException(ex); }
                finally { dispatcher.InvokeShutdown(); }
            });
            System.Windows.Threading.Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChatDetectsExpiredSessionEvenWhenReopened(bool reopen)
    {
        var main = Main();
        responses.Add(Session(true));
        await main.Api.RefreshSessionAsync();
        responses.Add(new AppTransactionHistoryDto(new AppMemberProfileDto("A", "Alice", "123", null), []));
        await main.TicketsCommand.ExecuteAsync(null);
        if (reopen)
        {
            responses.Add(new { signedIn = true, isMember = true });
            await main.ToggleChatCommand.ExecuteAsync(null);
            await main.ToggleChatCommand.ExecuteAsync(null);
        }
        main.Chat.Input = "private";
        main.Chat.Turns.Add(new ChatTurn("private"));
        responses.Add(new { signedIn = false, token = "fresh" });
        responses.Add(Array.Empty<AppMovieDto>());
        await main.ToggleChatCommand.ExecuteAsync(null);
        Assert.False(main.IsMember);
        Assert.False(main.IsChatOpen);
        Assert.Empty(main.Chat.Input);
        Assert.Empty(main.Chat.Turns);
        Assert.False(main.CanGoBack);
        Assert.IsType<HomeViewModel>(main.Current);
    }

    [Fact]
    public async Task ChatStaysHiddenUntilHistoryIsVerified()
    {
        var main = Main();
        responses.Add(Session(true));
        await main.Api.RefreshSessionAsync();
        main.Chat.Input = "private";
        var late = new TaskCompletionSource<HttpResponseMessage>();
        responses.Replies.Enqueue(late.Task);
        var opening = main.ToggleChatCommand.ExecuteAsync(null);
        Assert.False(main.IsChatOpen);
        late.SetException(new HttpRequestException());
        await opening;
        Assert.False(main.IsChatOpen);
        responses.Add(new { signedIn = true, isMember = true });
        await main.ToggleChatCommand.ExecuteAsync(null);
        Assert.True(main.IsChatOpen);
        Assert.Equal("private", main.Chat.Input);
    }

    [Fact]
    public async Task ResettingChatReloadsSeatsReleasedByServer()
    {
        var main = Main();
        var page = new SeatsViewModel(main, 1);
        var seat = new SeatDto(1, "A", 1, "Standard", null, SeatStatus.HeldByMe);
        var map = new AppSeatMapDto(1, 1, "Movie", "2D", "1", DateTime.Now.AddHours(1), true,
            DateTime.UtcNow.AddMinutes(5), [seat], [], 100, null, true, null);
        responses.Add(Session(true));
        responses.Add(map);
        await main.NavigateAsync(page);
        Assert.True(page.CanCheckout);
        responses.Add(new { });
        responses.Add(map with { Seats = [seat with { Status = SeatStatus.Available }], TicketTotal = 0,
            CanCheckout = false, HoldExpiresUtc = null });
        await main.Chat.NewCommand.ExecuteAsync(null);
        Assert.False(page.CanCheckout);
        Assert.Equal(0, page.Total);
        Assert.Null(page.Countdown);
        Assert.Single(responses.Bodies);
        page.Leave();
    }

    [Fact]
    public async Task ReturningDuringSeatReleaseRefreshesTheMap()
    {
        var main = Main();
        var page = new SeatsViewModel(main, 1);
        var seat = new SeatDto(1, "A", 1, "Standard", null, SeatStatus.HeldByMe);
        var map = new AppSeatMapDto(1, 1, "Movie", "2D", "1", DateTime.Now.AddHours(1), true,
            DateTime.UtcNow.AddMinutes(5), [seat], [], 100, null, true, null);
        responses.Add(Session(true));
        responses.Add(map);
        await main.NavigateAsync(page);
        var late = new TaskCompletionSource<HttpResponseMessage>();
        responses.Replies.Enqueue(late.Task);
        var releasing = page.ToggleCommand.ExecuteAsync(new SeatItem(seat));
        responses.Add(Array.Empty<AppMovieDto>());
        await main.HomeCommand.ExecuteAsync(null);
        await main.BackCommand.ExecuteAsync(null);
        var updated = map with { Seats = [seat with { Status = SeatStatus.Available }], TicketTotal = 0,
            CanCheckout = false, HoldExpiresUtc = null };
        responses.Add(updated);
        late.SetResult(new(HttpStatusCode.OK) { Content = JsonContent.Create(updated) });
        await releasing;
        Assert.Same(page, main.Current);
        Assert.Equal(0, page.Total);
        Assert.Null(page.Countdown);
        Assert.Equal(SeatStatus.Available, page.Map!.Seats.Single().Status);
        Assert.False(page.CanCheckout);
        page.Leave();
    }

    [Fact]
    public async Task LogoutLocksUntilBothResponseAndSessionConfirmSuccess()
    {
        var main = Main();
        responses.Add(Session(true));
        await main.Api.RefreshSessionAsync();
        main.Chat.Input = "private";
        main.Chat.Turns.Add(new ChatTurn("private"));
        responses.Add(new { }, HttpStatusCode.InternalServerError);
        responses.Add(Session(true));
        main.LogoutCommand.Execute(null);
        await Assert.IsType<ConfirmViewModel>(main.Overlay).ConfirmCommand.ExecuteAsync(null);
        Assert.True(main.LogoutLocked);
        Assert.Empty(main.Chat.Input);
        Assert.Empty(main.Chat.Turns);
        responses.Add(new { });
        responses.Add(Session(true));
        await main.RetryLogoutCommand.ExecuteAsync(null);
        Assert.True(main.LogoutLocked);
        responses.Add(new { });
        responses.Add(Session(false));
        responses.Add(Array.Empty<AppMovieDto>());
        await main.RetryLogoutCommand.ExecuteAsync(null);
        Assert.False(main.LogoutLocked);
        Assert.False(main.IsMember);
    }

    [Fact]
    public async Task ExpiredSessionDiscardsLateChatHistory()
    {
        var main = Main();
        responses.Add(Session(true));
        await main.Api.RefreshSessionAsync();
        var delayed = new TaskCompletionSource<HttpResponseMessage>();
        responses.Replies.Enqueue(delayed.Task);
        main.Chat.Input = "private";
        var open = main.Chat.OpenAsync();
        responses.Add(Session(false));
        responses.Add(Array.Empty<AppMovieDto>());
        await main.Api.RefreshSessionAsync();
        delayed.SetResult(new(HttpStatusCode.OK) { Content = JsonContent.Create(new {
            signedIn = true, starters = new[] { new ChatActionView("A", "ask", "private") } }) });
        await open;
        Assert.Empty(main.Chat.Starters);
        Assert.Empty(main.Chat.Input);
    }

    [Fact]
    public async Task LostQuoteDisablesConfirmationUntilRefreshed()
    {
        var main = Main();
        var page = new CheckoutViewModel(main, 1, null);
        responses.Add(Quote("old"));
        await main.NavigateAsync(page);
        Assert.True(page.CanConfirm);
        responses.Replies.Enqueue(Task.FromException<HttpResponseMessage>(new HttpRequestException()));
        await page.ApplyCodeCommand.ExecuteAsync(null);
        Assert.False(page.CanConfirm);
        Assert.True(page.NeedsQuote);
        await page.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(2, responses.Bodies.Count);
        responses.Add(Quote("new"));
        await page.ApplyCodeCommand.ExecuteAsync(null);
        Assert.True(page.CanConfirm);
        page.BenefitCode = "NEW";
        Assert.False(page.CanConfirm);
        page.Leave();
    }

    [Fact]
    public async Task OldQuoteCannotOverwriteNewerSelection()
    {
        var main = Main();
        var page = new CheckoutViewModel(main, 1, null);
        var delayed = new TaskCompletionSource<HttpResponseMessage>();
        responses.Replies.Enqueue(delayed.Task);
        var first = main.NavigateAsync(page);
        responses.Add(Quote("latest") with { Method = PaymentMethods.Credit, Total = 200 });
        page.PayByQr = false;
        Assert.True(main.IsBusy);
        delayed.SetResult(new(HttpStatusCode.OK) { Content = JsonContent.Create(Quote("stale")) });
        await first;
        Assert.False(main.IsBusy);
        Assert.False(page.PayByQr);
        Assert.Equal(200, page.Total);
        Assert.True(page.CanConfirm);
        page.Leave();
    }

    private static void CheckSelectionClicks(MainWindow host)
    {
        static void Flush()
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
        static void Click(System.Windows.FrameworkElement target)
        {
            Assert.True(target.IsVisible && target.IsEnabled && target.ActualWidth > 0);
            var point = new System.Windows.Point(target.ActualWidth / 2, target.ActualHeight / 2);
            var hit = Assert.IsAssignableFrom<System.Windows.DependencyObject>(target.InputHitTest(point));
            while (hit != target && hit is not System.Windows.Controls.Primitives.ButtonBase)
                hit = System.Windows.Media.VisualTreeHelper.GetParent(hit);
            if (hit is System.Windows.Controls.Primitives.ToggleButton toggle)
                ((System.Windows.Automation.Provider.IToggleProvider)
                    new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(toggle)).Toggle();
            else if (hit is System.Windows.Controls.Primitives.ButtonBase button)
                button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            else if (hit is System.Windows.Controls.ComboBoxItem item)
                item.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(
                    System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left)
                    { RoutedEvent = System.Windows.UIElement.MouseLeftButtonUpEvent });
            else throw new InvalidOperationException($"No button at center of {target.GetType().Name}");
            Flush();
        }
        var panel = new System.Windows.Controls.StackPanel { Width = 260, Margin = new System.Windows.Thickness(20) };
        var list = new System.Windows.Controls.ComboBox { Style = (System.Windows.Style)host.FindResource("WebSelect"),
            ItemsSource = new[] { "Mọi thể loại", "Hành động", "Gia đình" }, SelectedIndex = 0 };
        var date = new System.Windows.Controls.DatePicker { Style = (System.Windows.Style)host.FindResource("WebDatePicker"),
            SelectedDate = DateTime.UtcNow.AddHours(7).Date };
        DatePickerPast.SetBlock(date, true);
        panel.Children.Add(list);
        panel.Children.Add(date);
        host.Content = panel;
        host.Show();
        host.Activate();
        foreach (bool light in new[] { false, true })
        {
            host.ApplyTheme(light);
            Flush();
            var field = Assert.IsType<System.Windows.Controls.Border>(list.Template.FindName("Field", list));
            var box = Assert.IsType<System.Windows.Controls.Border>(date.Template.FindName("Box", date));
            foreach (var fill in new[] { field.Background, box.Background })
            {
                var color = Assert.IsType<System.Windows.Media.SolidColorBrush>(fill).Color;
                Assert.True(light ? color.R > 160 : color.R < 80);
            }
            Click(list);
            Assert.True(list.IsDropDownOpen, "ComboBox did not open");
            int index = light ? 2 : 1;
            Click(Assert.IsType<System.Windows.Controls.ComboBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(index)));
            Assert.Equal(index, list.SelectedIndex);
            Assert.False(list.IsDropDownOpen);
            Click(Assert.IsAssignableFrom<System.Windows.Controls.Button>(date.Template.FindName("PART_Button", date)));
            Assert.True(date.IsDropDownOpen, "Calendar did not open");
            var popup = Assert.IsType<System.Windows.Controls.Primitives.Popup>(date.Template.FindName("PART_Popup", date));
            var calendar = Assert.IsType<System.Windows.Controls.Calendar>(popup.Child);
            var previous = date.SelectedDate!.Value;
            foreach (var key in new[] { System.Windows.Input.Key.Right })
            {
                calendar.RaiseEvent(new System.Windows.Input.KeyEventArgs(
                    System.Windows.Input.Keyboard.PrimaryDevice, System.Windows.PresentationSource.FromVisual(calendar),
                    Environment.TickCount, key) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
                Flush();
            }
            Assert.Equal(previous.AddDays(1), date.SelectedDate);
            Click(Assert.IsAssignableFrom<System.Windows.Controls.Button>(date.Template.FindName("PART_Button", date)));
            Assert.False(date.IsDropDownOpen);
        }

    }

    [Fact]
    public async Task CustomerViewsLoadWithApplicationResources()
    {
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App();
                app.InitializeComponent();
                var window = new MainWindow { DataContext = Main() };
                var darkSurface = ((System.Windows.Media.SolidColorBrush)window.FindResource("Surface")).Color;
                var darkText = ((System.Windows.Media.SolidColorBrush)window.FindResource("HeaderTitle")).Color;
                window.ApplyTheme(true);
                Assert.NotEqual(darkSurface, ((System.Windows.Media.SolidColorBrush)window.FindResource("Surface")).Color);
                Assert.NotEqual(darkText, ((System.Windows.Media.SolidColorBrush)window.FindResource("HeaderTitle")).Color);
                Assert.Equal(System.Windows.Visibility.Visible, ((System.Windows.Controls.Grid)window.FindName("NightSky")).Visibility);
                window.ApplyTheme(false);
                Assert.Equal(darkSurface, ((System.Windows.Media.SolidColorBrush)window.FindResource("Surface")).Color);
                Assert.Equal(darkText, ((System.Windows.Media.SolidColorBrush)window.FindResource("HeaderTitle")).Color);
                var root = Assert.IsType<System.Windows.Controls.Grid>(window.Content);
                var content = Assert.IsType<System.Windows.Controls.Grid>(root.Children[1]);
                var main = (MainViewModel)window.DataContext;
                window.Content = null;
                root.DataContext = main;
                foreach (var (width, height, scale) in new[] { (1360, 860, 1d), (1366, 768, 1.25), (1920, 1080, 1.5), (900, 560, 1d) })
                {
                    var size = new System.Windows.Size(width / scale, height / scale);
                    root.Measure(size);
                    root.Arrange(new System.Windows.Rect(size));
                    root.UpdateLayout();
                    Assert.True(content.ActualHeight > 0);
                    var bounds = content.TransformToAncestor(root).TransformBounds(new System.Windows.Rect(content.RenderSize));
                    Assert.InRange(bounds.Width, 1, size.Width + 1);
                    Assert.InRange(bounds.Height, 1, size.Height + 1);
                }
                main.LogoutLocked = true;
                Assert.Equal(System.Windows.Visibility.Collapsed, content.Visibility);
                main.LogoutLocked = false;
                Assert.Equal(System.Windows.Visibility.Visible, content.Visibility);
                var film = new Views.MovieView();
                var feature = Assert.IsType<System.Windows.Controls.Grid>(film.FindName("Feature"));
                var art = Assert.IsType<System.Windows.Controls.Border>(film.FindName("Atmosphere"));
                var copy = Assert.IsType<System.Windows.Controls.StackPanel>(film.FindName("Synopsis"));
                foreach (var genre in new[] { "Viễn tưởng", "Hành động", "Kinh dị", "Gia đình", "Tình cảm" })
                {
                    feature.DataContext = new AppMovieDto(1, "Hành trình qua những vì sao", genre, "T13", 125,
                        "IMAX", "Một chuyến đi xuyên ngân hà.", null, true, null, null, 0);
                    Assert.IsType<System.Windows.Media.DrawingBrush>(art.Background);
                    foreach (var width in new[] { 1440, 390, 360 })
                    {
                        var viewport = new System.Windows.Size(width, 900);
                        film.Measure(viewport);
                        film.Arrange(new System.Windows.Rect(viewport));
                        film.UpdateLayout();
                        var image = art.TransformToAncestor(feature).TransformBounds(new System.Windows.Rect(art.RenderSize));
                        var text = copy.TransformToAncestor(feature).TransformBounds(new System.Windows.Rect(copy.RenderSize));
                        Assert.True(image.Width > 0 && text.Width > 0);
                        Assert.True(width < 820 ? image.Bottom <= text.Top : text.Right <= image.Left);
                        Assert.True(Math.Max(image.Right, text.Right) <= feature.ActualWidth + 1);
                    }
                }

                Assert.NotSame(SeatBrushConverter.For(SeatStatus.Available),
                    SeatBrushConverter.For(SeatStatus.Available, "VIP"));
                Assert.NotSame(SeatBrushConverter.For(SeatStatus.Available, "VIP"),
                    SeatBrushConverter.For(SeatStatus.Available, "VIP", true));
                foreach (var state in new[] { SeatStatus.Held, SeatStatus.Sold, SeatStatus.HeldByMe })
                    Assert.Same(SeatBrushConverter.For(state), SeatBrushConverter.For(state, "VIP", true));

                var seats = new Views.SeatsView { DataContext = new SeatsViewModel(main, 1) };
                var preview = Assert.IsType<AuditoriumPreview>(seats.FindName("Preview"));
                var seat = new SeatDto(1, "A", 1, "Standard", null, SeatStatus.Available);
                var map = new AppSeatMapDto(1, 1, "Movie", "2D", "1", DateTime.Now.AddHours(1), true,
                    null, [seat], [], 0, null, false, null);
                preview.Map = map;
                // Keep the pointer over the first seat as each new server status arrives.
                foreach (var status in new[] { SeatStatus.HeldByMe, SeatStatus.Available, SeatStatus.Held, SeatStatus.Sold })
                {
                    preview.HighlightSeat(seat.Id);
                    preview.Map = map with { Seats = [seat with { Status = status }] };
                    Assert.Equal(status, preview.Map.Seats.Single().Status);
                }
                const string poster = "/customer/posters/cuoc_dua_cuoi_cung_trailer.jpg";
                var images = new ImageUrlConverter();
                foreach (string file in Galaxy.PhotoNames)
                {
                    var path = "/customer/posters/" + file;
                    var portrait = Galaxy.LocalPhoto(path);
                    var backdrop = Galaxy.LocalPhoto(path, wide: true);
                    Assert.NotNull(portrait);
                    Assert.NotNull(backdrop);
                    Assert.NotEqual(portrait, backdrop);
                    foreach (var kind in new[] { "poster", "wide" })
                    {
                        var decodedArt = Assert.IsType<System.Windows.Media.Imaging.BitmapImage>(
                            images.Convert(path, typeof(System.Windows.Media.ImageSource), kind, System.Globalization.CultureInfo.InvariantCulture));
                        Assert.True(decodedArt.PixelHeight > 0 && decodedArt.PixelWidth > 0, file);
                        if (kind == "wide") Assert.True(decodedArt.PixelWidth > decodedArt.PixelHeight, file);
                    }
                }
                var background = new System.Windows.Media.Imaging.BitmapImage(Galaxy.Earth);
                Assert.True(background.PixelWidth >= 1500 && background.PixelHeight >= 1000);
                var uri = Galaxy.LocalPhoto(poster);
                Assert.NotNull(uri);
                var decoded = new System.Windows.Media.Imaging.BitmapImage(uri);
                Assert.True(decoded.PixelWidth >= 600);
                var sample = new AppMovieDto(1, "Cuộc Đua Cuối Cùng", "Hành động", "T16", 120, "IMAX",
                    "Một cuộc đua dưới ánh đèn đêm.", poster, true, DateTime.Now.AddHours(1), null, 0);
                var home = new HomeViewModel(main);
                home.Slides.Add(new HeroSlide(sample, 0));
                home.Hero = home.Slides[0];
                home.Shelves.Add(new MovieShelf("Đang chiếu", [sample]));
                var films = new Views.HomeView { DataContext = home };
                var timetable = new ScheduleViewModel(main);
                timetable.Movies.Add(new ShowGroup(sample.Title, sample.Format, 1, poster,
                    [new ShowItem(new AppScreeningDto(1, "Hà Đông", "", "Phòng 1", DateTime.Now,
                        DateTime.Now.AddHours(2), 30), "Hà Đông", true)]));
                var quickCards = Assert.IsType<System.Windows.Controls.Border>(films.FindName("ComboCard"));
                ((System.Windows.Controls.Grid)quickCards.Parent).Visibility = System.Windows.Visibility.Visible;
                var schedule = new Views.ScheduleView { DataContext = timetable };
                var membership = new Views.MemberView();
                foreach (var (w, h, dpi) in new[] { (1280,720,1d), (1536,864,1.25), (1920,1080,1d) })
                {
                    var screen = new System.Windows.Size(w / dpi, h / dpi);
                    foreach (var page in new System.Windows.Controls.UserControl[] { films, schedule, membership, seats })
                    {
                        page.Measure(screen);
                        page.Arrange(new System.Windows.Rect(screen));
                        page.UpdateLayout();
                        Assert.InRange(page.ActualWidth, 1, screen.Width + 1);
                    }
                    Assert.Equal(1, System.Windows.Controls.Grid.GetColumn(quickCards));
                    var stage = Assert.IsType<System.Windows.Controls.Grid>(films.FindName("PosterStage"));
                    Assert.True(stage.ActualWidth > 0);
                    Assert.InRange(stage.ActualHeight, stage.ActualWidth * 9 / 16 - 2, stage.ActualWidth * 9 / 16 + 2);
                    var bill = Assert.IsType<System.Windows.Controls.Border>(seats.FindName("BillPanel"));
                    Assert.Equal(1, System.Windows.Controls.Grid.GetColumn(bill));
                }
                _ = new Views.ReceiptView();
                _ = new Views.CheckoutView { DataContext = new CheckoutViewModel(main, 1, null) };
                CheckSelectionClicks(window);
                window.Close();
                loaded.SetResult();
            }
            catch (Exception ex) { loaded.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void EndpointPrefersMachineSettingAndRejectsInvalidOverrides()
    {
        const string local = "http://localhost:5298/";
        Assert.Equal(local, CustomerApi.ResolveEndpoint(local, null)?.AbsoluteUri);
        Assert.Equal("https://cinema.test/", CustomerApi.ResolveEndpoint(local, "https://cinema.test")?.AbsoluteUri);
        Assert.Null(CustomerApi.ResolveEndpoint(local, "invalid"));
        Assert.Null(CustomerApi.ResolveEndpoint(local, "file:///C:/"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateReceiptCannotReopenAfterLogout(bool fromChat)
    {
        var main = Main();
        responses.Add(Session(true));
        await main.Api.RefreshSessionAsync();
        var page = new TicketsViewModel(main);
        responses.Add(new AppTransactionHistoryDto(null, [new(42, "OLD", "OLD", DateTime.Now, 100, "Paid", "A", "Online", "M", null)]));
        await main.NavigateAsync(page);
        var late = new TaskCompletionSource<HttpResponseMessage>();
        responses.Replies.Enqueue(late.Task);
        var loading = fromChat ? main.HandleLinkAsync("/khach/gio/1?handler=Booking&orderId=42")
            : page.OpenCommand.ExecuteAsync(page.Transactions.Single());
        responses.Add(new { });
        responses.Add(Session(false));
        responses.Add(Array.Empty<AppMovieDto>());
        await main.RetryLogoutCommand.ExecuteAsync(null);
        Assert.False(main.IsMember);
        late.SetResult(new(HttpStatusCode.OK) { Content = JsonContent.Create(new AppReceiptDto(1, "OLD", true, null)) });
        await loading;
        Assert.IsType<HomeViewModel>(main.Current);
        Assert.False(main.CanGoBack);
        Assert.False(main.NoticeIsError);
    }

    [Fact]
    public async Task SuccessfulPaymentWhileAwayShowsReceiptOnReturn()
    {
        var main = Main();
        var page = new CheckoutViewModel(main, 1, null);
        responses.Add(Quote("original"));
        await main.NavigateAsync(page);
        var late = new TaskCompletionSource<HttpResponseMessage>();
        responses.Replies.Enqueue(late.Task);
        var paying = page.ConfirmCommand.ExecuteAsync(null);
        responses.Add(Array.Empty<AppMovieDto>());
        await main.HomeCommand.ExecuteAsync(null);
        late.SetResult(new(HttpStatusCode.OK) { Content = JsonContent.Create(new AppReceiptDto(1, "ABC", true, null)) });
        await paying;
        Assert.IsType<HomeViewModel>(main.Current);
        await main.BackCommand.ExecuteAsync(null);
        Assert.False(page.PendingConfirmation);
        Assert.Equal("ABC", Assert.IsType<ReceiptViewModel>(main.Current).Receipt.BookingCode);
        Assert.False(main.CanGoBack);
        Assert.Equal(2, responses.Bodies.Count);
    }

    [Fact]
    public async Task LatePaymentDoesNotOpenReceiptAfterLogout()
    {
        var main = Main();
        responses.Add(Session(true));
        await main.Api.RefreshSessionAsync();
        var page = new CheckoutViewModel(main, 1, null);
        responses.Add(Quote("old"));
        await main.NavigateAsync(page);
        var late = new TaskCompletionSource<HttpResponseMessage>();
        responses.Replies.Enqueue(late.Task);
        var paying = page.ConfirmCommand.ExecuteAsync(null);
        responses.Add(new { });
        responses.Add(Session(false));
        responses.Add(Array.Empty<AppMovieDto>());
        await main.RetryLogoutCommand.ExecuteAsync(null);
        late.SetResult(new(HttpStatusCode.OK) { Content = JsonContent.Create(new AppReceiptDto(1, "OLD", true, null)) });
        await paying;
        Assert.False(main.IsMember);
        Assert.IsType<HomeViewModel>(main.Current);
        Assert.False(main.CanGoBack);
    }

    [Fact]
    public async Task DraftConflictRetriesSameDraftAndRecognizesExistingReceipt()
    {
        var main = Main();
        var key = Guid.NewGuid();
        var page = new CheckoutViewModel(main, 1, key);
        responses.Add(Quote("invalid") with { Error = "Conflict", QuoteToken = null }, HttpStatusCode.Conflict);
        await main.NavigateAsync(page);
        Assert.Equal("Conflict", page.Error);
        Assert.False(page.CanConfirm);
        Assert.True(page.NeedsQuote);
        responses.Add(new AppReceiptDto(1, "PAID", true, null));
        await page.ApplyCodeCommand.ExecuteAsync(null);
        Assert.Equal(responses.Bodies[0], responses.Bodies[1]);
        Assert.Equal("PAID", Assert.IsType<ReceiptViewModel>(main.Current).Receipt.BookingCode);
        Assert.False(main.CanGoBack);
    }

    [Fact]
    public async Task DraftRetryPreservesKeyUntilQuoteArrives()
    {
        var main = Main();
        var key = Guid.NewGuid();
        var page = new CheckoutViewModel(main, 1, key);
        responses.Replies.Enqueue(Task.FromException<HttpResponseMessage>(new HttpRequestException()));
        await main.NavigateAsync(page);
        Assert.True(page.NeedsQuote);
        responses.Add(Quote("new"));
        await page.ApplyCodeCommand.ExecuteAsync(null);
        Assert.Contains(key.ToString(), responses.Bodies.Last());
        Assert.True(page.CanConfirm);
        responses.Add(Quote("updated"));
        await page.ApplyCodeCommand.ExecuteAsync(null);
        Assert.DoesNotContain(key.ToString(), responses.Bodies.Last());
        page.Leave();
    }

    [Fact]
    public async Task LostConfirmationRetriesWithOriginalToken()
    {
        var main = Main();
        var page = new CheckoutViewModel(main, 1, null);
        responses.Add(Quote("original"));
        await main.NavigateAsync(page);
        responses.Replies.Enqueue(Task.FromException<HttpResponseMessage>(new HttpRequestException()));
        await page.ConfirmCommand.ExecuteAsync(null);
        Assert.True(page.PendingConfirmation);
        Assert.False(page.CanConfirm);
        await page.LoadAsync();
        responses.Add(new AppReceiptDto(1, "ABC", true, null));
        await page.ConfirmCommand.ExecuteAsync(null);
        Assert.IsType<ReceiptViewModel>(main.Current);
        Assert.Equal(3, responses.Bodies.Count);
        Assert.Equal(responses.Bodies[1], responses.Bodies[2]);
        Assert.Contains("original", responses.Bodies[2]);
    }

    [Fact]
    public async Task CannotContinueDuringSeatChangeOrAfterExpiry()
    {
        var main = Main();
        var page = new SeatsViewModel(main, 1);
        var seat = new SeatDto(1, "A", 1, "Standard", null, SeatStatus.HeldByMe);
        var map = new AppSeatMapDto(1, 1, "Movie", "2D", "1", DateTime.Now.AddHours(1), true,
            DateTime.UtcNow.AddMinutes(5), [seat], [], 100, null, true, null);
        responses.Add(Session(true));
        responses.Add(map);
        await main.NavigateAsync(page);
        Assert.True(page.ContinueCommand.CanExecute(null));
        var delayed = new TaskCompletionSource<HttpResponseMessage>();
        responses.Replies.Enqueue(delayed.Task);
        var release = page.ToggleCommand.ExecuteAsync(new SeatItem(seat));
        Assert.False(page.ContinueCommand.CanExecute(null));
        await page.ContinueCommand.ExecuteAsync(null);
        Assert.Same(page, main.Current);
        delayed.SetResult(new(HttpStatusCode.OK) { Content = JsonContent.Create(map with { HoldExpiresUtc = DateTime.UtcNow.AddSeconds(-1) }) });
        await release;
        Assert.False(page.Busy);
        Assert.False(page.ContinueCommand.CanExecute(null));
        page.Leave();
    }

    [Fact]
    public async Task MovieViewModelFiltersReviewsByStarAndSpoilerAndShowsPendingOwnReview()
    {
        var main = Main();
        var movie = new AppMovieDto(1, "Biệt Đội Ngân Hà", "Viễn tưởng", "T13", 120, "3D", "Mô tả", null, false, null, 4.0, 3);
        var reviews = new List<AppReviewDto>
        {
            new(1, 5, "Rất hay", false, DateTime.Now),
            new(2, 5, "Cảnh cuối bất ngờ", true, DateTime.Now),
            new(3, 3, "Bình thường", false, DateTime.Now),
        };
        var mine = new AppMyReviewDto(4, 4, "Vừa xem xong", "PendingModeration", false, DateTime.Now);
        responses.Add(new AppMovieDetailDto(movie, "Tóm tắt", ["Hay"], [], reviews, false, DateOnly.FromDateTime(DateTime.Today), [], null, mine));

        var vm = new MovieViewModel(main, 1, DateOnly.FromDateTime(DateTime.Today));
        await vm.LoadAsync();

        Assert.Equal(3, vm.TotalReviews);
        Assert.Equal(mine, vm.MyReview);
        Assert.True(vm.IsMyReviewPending);
        Assert.Contains("Đang chờ", vm.MyReviewStatusLabel);

        vm.SelectedStarFilter = vm.StarFilterOptions.Single(o => o.Stars == 5);
        Assert.Equal(2, vm.TotalReviews);

        vm.HideSpoilers = true;
        Assert.Single(vm.Reviews);
        Assert.Equal(1, vm.Reviews[0].Review.Id);

        vm.ClearReviewFiltersCommand.Execute(null);
        Assert.Equal(3, vm.TotalReviews);
        Assert.False(vm.HasActiveReviewFilter);
    }

    [Fact]
    public async Task CheckoutBlocksDirectConfirmForQrUntilSimulatedQrPaymentCompletes()
    {
        var main = Main();
        var page = new CheckoutViewModel(main, 1, null);
        var quote = new AppQuoteDto(1, [new("A1", "Adult", 75000)], [], [], 0, 75000, "tok-qr", null,
            PaymentMethods.QR, null, DateTime.UtcNow.AddMinutes(5));
        responses.Add(quote);
        await page.LoadAsync();

        Assert.True(page.PayByQr);
        Assert.True(page.CanConfirm);
        Assert.False(page.CanDirectConfirm);
        Assert.True(page.NeedsQrConfirmationHint);

        // Chuyển sang Thẻ tín dụng thì cho phép xác nhận trực tiếp
        responses.Add(quote with { Method = PaymentMethods.Credit });
        page.PayByQr = false;
        await Task.Delay(50);
        Assert.True(page.CanDirectConfirm);
        Assert.False(page.NeedsQrConfirmationHint);
        page.Leave();
    }
}
