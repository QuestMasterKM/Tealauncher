using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tealauncher.Core.Social;
using Tealauncher.Services;

namespace Tealauncher.Views;

public partial class ConnectionCheckWindow : Window
{
    CheckReport? _report;

    public ConnectionCheckWindow()
    {
        InitializeComponent();
        Opened += (_, _) => _ = RunAsync();
    }

    async Task RunAsync()
    {
        StepsPanel.Children.Clear();
        VerdictBox.IsVisible = false;
        Busy.IsVisible = true;
        CopyButton.IsEnabled = false;
        AgainButton.IsEnabled = false;
        var progress = new Progress<CheckStep>(s => Dispatcher.UIThread.Post(() => StepsPanel.Children.Add(Row(s))));
        try
        {
            _report = await Task.Run(() => ConnectionCheck.RunAsync(progress, CancellationToken.None));
            await Task.Delay(100);
            ShowVerdict(_report);
        }
        catch (Exception e)
        {
            VerdictText.Text = e.Message;
            VerdictBox.IsVisible = true;
        }
        finally
        {
            Busy.IsVisible = false;
            CopyButton.IsEnabled = _report != null;
            AgainButton.IsEnabled = true;
        }
    }

    static Control Row(CheckStep s)
    {
        var (mark, color) = s.State switch
        {
            CheckState.Ok => ("✔", "#5BD27A"),
            CheckState.Fail => ("✖", "#FF7B72"),
            CheckState.Warn => ("⚠", "#E3C26B"),
            _ => ("•", "#9AA0A6")
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("28,*") };
        grid.Children.Add(new TextBlock { Text = mark, Foreground = new SolidColorBrush(Color.Parse(color)), FontSize = 16, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Top });
        var text = new StackPanel { Spacing = 1 };
        text.Children.Add(new TextBlock { Text = s.Title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (s.Detail.Length > 0) text.Children.Add(new SelectableTextBlock { Text = s.Detail, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return grid;
    }

    void ShowVerdict(CheckReport report)
    {
        VerdictText.Text = Loc.T("check_verdict_" + report.Verdict.ToString().ToLowerInvariant(), ConnectionCheck.ServerIp);
        VerdictText.Foreground = new SolidColorBrush(Color.Parse(report.Verdict == CheckVerdict.AllGood ? "#5BD27A" : "#E3C26B"));
        VerdictBox.IsVisible = true;
        var file = report.ZapretExcludeFile;
        if (report.ZapretRunning && file != null)
        {
            ZapretPanel.IsVisible = true;
            var done = ConnectionCheck.IsExcluded(file, ConnectionCheck.ServerIp);
            ZapretText.Text = done ? Loc.T("check_zapretAlready") : Loc.T("check_zapretOffer", file);
            ZapretButton.Content = Loc.T("check_zapretButton");
            ZapretButton.IsVisible = !done;
        }
        else if (report.ZapretRunning)
        {
            ZapretPanel.IsVisible = true;
            ZapretText.Text = Loc.T("check_zapretManual", ConnectionCheck.ServerIp);
            ZapretButton.IsVisible = false;
        }
        else ZapretPanel.IsVisible = false;
    }

    async void OnZapret(object? sender, RoutedEventArgs e)
    {
        if (_report?.ZapretExcludeFile is not { } file) return;
        if (!await Dialogs.Confirm(Loc.T("check_zapretButton"), Loc.T("check_zapretConfirm", ConnectionCheck.ServerIp, file))) return;
        try
        {
            ConnectionCheck.AddExclusion(file, ConnectionCheck.ServerIp);
            ZapretText.Text = Loc.T("check_zapretDone");
            ZapretButton.IsVisible = false;
        }
        catch (Exception ex)
        {
            ZapretText.Text = Loc.T("check_zapretFailed", ex.Message, ConnectionCheck.ServerIp, file);
        }
    }

    async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (_report == null || Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(ConnectionCheck.Text(_report));
        CopyButton.Content = Loc.T("check_copied");
    }

    void OnAgain(object? sender, RoutedEventArgs e)
    {
        CopyButton.Content = Loc.T("check_copy");
        _ = RunAsync();
    }

    void OnClose(object? sender, RoutedEventArgs e) => Close();
}
