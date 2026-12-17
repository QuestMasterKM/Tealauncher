using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class FriendsWindow : Window
{
    SocialViewModel? _vm;

    public FriendsWindow()
    {
        InitializeComponent();
        Activated += (_, _) => { if (_vm != null) _vm.FriendsWindowVisible = true; };
        Deactivated += (_, _) => { if (_vm != null) _vm.FriendsWindowVisible = false; };
        Closed += (_, _) =>
        {
            if (_vm == null) return;
            _vm.FriendsWindowVisible = false;
            _vm.PropertyChanged -= OnVmChanged;
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _vm = DataContext as SocialViewModel;
        if (_vm == null) return;
        _vm.PropertyChanged += OnVmChanged;
        Hook();
        _ = _vm.ReloadFriendsAsync();
    }

    INotifyCollectionChanged? _hooked;

    void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SocialViewModel.Messages)) Hook();
    }

    void Hook()
    {
        if (_hooked != null) _hooked.CollectionChanged -= OnMessages;
        _hooked = _vm?.Messages;
        if (_hooked != null) _hooked.CollectionChanged += OnMessages;
        ScrollDown();
    }

    void OnMessages(object? sender, NotifyCollectionChangedEventArgs e) => ScrollDown();

    void ScrollDown() => Dispatcher.UIThread.Post(() => ChatScroll.ScrollToEnd(), DispatcherPriority.Background);

    void OnChatKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _vm?.SendChatCommand.Execute(null);
    }

    void OnAddKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _vm?.AddFriendCommand.Execute(null);
    }

    void OnOpenAccounts(object? sender, RoutedEventArgs e)
    {
        if (App.MainWindow?.DataContext is MainWindowViewModel main) main.OpenAccountsCommand.Execute(null);
    }
}
