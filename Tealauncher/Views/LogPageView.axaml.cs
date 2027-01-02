using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class LogPageView : UserControl
{
    public LogPageView()
    {
        InitializeComponent();
    }

    LogPageViewModel? Vm => DataContext as LogPageViewModel;

    async Task CopyAsync(string text)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
    }

    async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        await CopyAsync(vm.AllText);
        vm.Note = Loc.T("console_copied");
    }

    async void OnCopyErrors(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var text = vm.ErrorText;
        if (text.Length > 0) await CopyAsync(text);
        vm.Note = Loc.T(text.Length > 0 ? "console_copied" : "console_noErrors");
    }

    void OnBottom(object? sender, RoutedEventArgs e) => Log.ScrollDown();

    void OnFind(object? sender, RoutedEventArgs e) => FindNext();

    void OnSearchKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) FindNext();
    }

    void FindNext()
    {
        if (Vm is not { } vm || string.IsNullOrWhiteSpace(vm.Search)) return;
        vm.AutoScroll = false;
        vm.Note = Log.FindNext(vm.Search) ? "" : Loc.T("console_notFound");
    }
}
