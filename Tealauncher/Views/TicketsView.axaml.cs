using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class TicketsView : UserControl
{
    public TicketsView()
    {
        InitializeComponent();
        ReplyBox.AddHandler(KeyDownEvent, OnReplyKey, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) =>
        {
            if (DataContext is TicketsViewModel vm)
                vm.Messages.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(() => MessagesScroll.ScrollToEnd(), DispatcherPriority.Background);
        };
    }

    void OnReplyKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers.HasFlag(KeyModifiers.Shift)) return;
        e.Handled = true;
        (DataContext as TicketsViewModel)?.ReplyCommand.Execute(null);
    }
}
