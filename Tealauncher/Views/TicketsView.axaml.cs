using Avalonia.Controls;
using Avalonia.Threading;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class TicketsView : UserControl
{
    public TicketsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is TicketsViewModel vm)
                vm.Messages.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(() => MessagesScroll.ScrollToEnd(), DispatcherPriority.Background);
        };
    }
}
