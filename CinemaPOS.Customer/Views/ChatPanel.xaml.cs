using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CinemaPOS.Customer.ViewModels;

namespace CinemaPOS.Customer.Views;

public partial class ChatPanel : UserControl
{
    private ChatViewModel? chat;

    public ChatPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (chat is not null) chat.Scrolled -= ScrollToEnd;
            chat = e.NewValue as ChatViewModel;
            if (chat is not null) chat.Scrolled += ScrollToEnd;
        };
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) Dispatcher.BeginInvoke(() => InputBox.Focus(), DispatcherPriority.Input); };
    }

    private void ScrollToEnd() => Dispatcher.BeginInvoke(() => Scroller.ScrollToEnd(), DispatcherPriority.Background);

    private void InputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || chat is null) return;
        e.Handled = true;
        if (chat.SendInputCommand.CanExecute(null)) chat.SendInputCommand.Execute(null);
    }
}
