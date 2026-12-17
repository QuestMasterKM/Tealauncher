using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class LogPageView : UserControl
{
    LogPageViewModel? _vm;
    int _searchIndex = -1;

    public LogPageView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm != null) _vm.Lines.CollectionChanged -= OnLinesChanged;
        _vm = DataContext as LogPageViewModel;
        if (_vm != null)
        {
            _vm.Lines.CollectionChanged += OnLinesChanged;
            Dispatcher.UIThread.Post(ScrollToEnd, DispatcherPriority.Background);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_vm != null) _vm.Lines.CollectionChanged -= OnLinesChanged;
        _vm = null;
    }

    void OnLinesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_vm?.AutoScroll == true && e.Action == NotifyCollectionChangedAction.Add)
            Dispatcher.UIThread.Post(ScrollToEnd, DispatcherPriority.Background);
    }

    void ScrollToEnd()
    {
        if (_vm == null || _vm.Lines.Count == 0) return;
        LogList.ScrollIntoView(_vm.Lines.Count - 1);
    }

    async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard != null) await clipboard.SetTextAsync(_vm.AllText);
    }

    void OnBottom(object? sender, RoutedEventArgs e) => ScrollToEnd();

    void OnFind(object? sender, RoutedEventArgs e) => FindNext();

    void OnSearchKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) FindNext();
    }

    void FindNext()
    {
        if (_vm == null || string.IsNullOrWhiteSpace(_vm.Search)) return;
        var lines = _vm.Lines;
        for (var step = 1; step <= lines.Count; step++)
        {
            var i = (_searchIndex + step) % lines.Count;
            if (!lines[i].Text.Contains(_vm.Search, StringComparison.OrdinalIgnoreCase)) continue;
            _searchIndex = i;
            _vm.AutoScroll = false;
            LogList.SelectedIndex = i;
            LogList.ScrollIntoView(i);
            return;
        }
    }
}
