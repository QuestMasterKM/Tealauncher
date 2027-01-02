using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Tealauncher.Services;

public static class Dialogs
{
    public static Task Info(string title, string text) => Show(title, text, false, false);

    public static Task Error(string title, string text) => Show(title, text, false, true);

    public static async Task<bool> Confirm(string title, string text) => await Show(title, text, true, false);

    public static Task InfoWithLinks(string title, string text, params (string Label, string Url)[] links) => Show(title, text, false, false, links);

    static async Task<bool> Show(string title, string text, bool confirm, bool error, (string Label, string Url)[]? links = null)
    {
        var owner = App.ActiveWindow;
        var window = CreateWindow(title);
        var result = false;
        var ok = new Button { Content = confirm ? Loc.T("common_yes") : "OK", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
        ok.Classes.Add("accent");
        ok.Click += (_, _) => { result = true; window.Close(); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (label, url) in links ?? [])
        {
            var link = new Button { Content = label, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            link.Click += (_, _) => OpenUrl(url);
            buttons.Children.Insert(0, link);
        }
        buttons.Children.Add(ok);
        if (confirm)
        {
            var cancel = new Button { Content = Loc.T("common_no"), MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
            cancel.Click += (_, _) => window.Close();
            buttons.Children.Add(cancel);
        }
        var body = new SelectableTextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 520
        };
        if (error) body.Foreground = new SolidColorBrush(Color.Parse("#FF8A80"));
        window.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 16,
            Children = { new ScrollViewer { Content = body, MaxHeight = 360 }, buttons }
        };
        if (owner != null) await window.ShowDialog(owner);
        else window.Show();
        return result;
    }

    public static async Task ShowImage(Avalonia.Media.Imaging.Bitmap image)
    {
        var owner = App.ActiveWindow ?? App.MainWindow;
        if (owner == null) return;
        await new Window
        {
            Title = Loc.T("ticket_image"),
            Width = Math.Min(1200, image.Size.Width + 40),
            Height = Math.Min(860, image.Size.Height + 60),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Image { Source = image, Stretch = Stretch.Uniform, Margin = new Thickness(10) }
        }.ShowDialog(owner);
    }

    public static async Task<int> Choice(string title, string text, params string[] options)
    {
        var owner = App.ActiveWindow ?? App.Reveal();
        if (owner == null) return -1;
        var window = CreateWindow(title);
        var result = -1;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        for (var i = 0; i < options.Length; i++)
        {
            var index = i;
            var button = new Button { Content = options[i], MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = i == 0 };
            if (i == 0) button.Classes.Add("accent");
            button.Click += (_, _) => { result = index; window.Close(); };
            buttons.Children.Add(button);
        }
        window.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 16,
            Children = { new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 }, buttons }
        };
        await window.ShowDialog(owner);
        return result;
    }

    public static async Task<bool> ModThreats(IReadOnlyList<Core.Security.ScanResult> results, string owner)
    {
        var moved = new List<(Core.Security.ScanResult Result, string Path)>();
        foreach (var r in results)
        {
            try
            {
                moved.Add((r, Core.Security.ModGuard.Quarantine(r, owner)));
            }
            catch (IOException)
            {
            }
        }
        var owner_ = App.ActiveWindow ?? App.Reveal();
        if (owner_ == null) return false;
        var window = CreateWindow(Loc.T("scan_title"));
        var trust = false;
        var list = new StackPanel { Spacing = 10 };
        foreach (var r in results)
        {
            var danger = r.Verdict == Core.Security.ScanVerdict.Dangerous;
            var item = new StackPanel { Spacing = 3 };
            item.Children.Add(new TextBlock
            {
                Text = (danger ? "⛔ " : "⚠ ") + r.FileName + " - " + Loc.T(danger ? "scan_dangerous" : "scan_suspicious"),
                FontWeight = FontWeight.SemiBold,
                Foreground = new SolidColorBrush(Color.Parse(danger ? "#FF8A80" : "#E3C26B")),
                TextWrapping = TextWrapping.Wrap
            });
            foreach (var f in r.Findings.Take(5))
                item.Children.Add(new TextBlock { Text = "• " + Core.Security.ModScanner.Explain(f.Rule), TextWrapping = TextWrapping.Wrap, FontSize = 12 });
            var where = r.Findings.FirstOrDefault()?.Where;
            if (where != null) item.Children.Add(new SelectableTextBlock { Text = where, FontSize = 11, Opacity = 0.6, TextWrapping = TextWrapping.Wrap });
            list.Children.Add(item);
        }
        var keep = new Button { Content = Loc.T("scan_keep"), MinWidth = 120, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
        keep.Classes.Add("accent");
        keep.Click += (_, _) => window.Close();
        var allow = new Button { Content = Loc.T("scan_trust"), MinWidth = 120, HorizontalContentAlignment = HorizontalAlignment.Center };
        allow.Click += async (_, _) =>
        {
            if (!await Confirm(Loc.T("scan_trustTitle"), Loc.T("scan_trustConfirm"))) return;
            trust = true;
            window.Close();
        };
        var folder = new Button { Content = Loc.T("scan_folder"), HorizontalContentAlignment = HorizontalAlignment.Center };
        folder.Click += (_, _) => OpenPath(Core.Security.ModGuard.QuarantineDir);
        window.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 14,
            MaxWidth = 620,
            Children =
            {
                new TextBlock { Text = Loc.T("scan_intro"), TextWrapping = TextWrapping.Wrap },
                new ScrollViewer { Content = list, MaxHeight = 380 },
                new TextBlock { Text = Loc.T("scan_hint"), TextWrapping = TextWrapping.Wrap, FontSize = 11, Opacity = 0.7 },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { folder, allow, keep } }
            }
        };
        await window.ShowDialog(owner_);
        if (!trust) return false;
        foreach (var (r, path) in moved)
        {
            Core.Security.ModGuard.Trust(r);
            Core.Security.ModGuard.Restore(path, r);
        }
        return true;
    }

    public static async Task<int> Pick(string title, string text, IReadOnlyList<string> items, string accept)
    {
        var owner = App.ActiveWindow ?? App.Reveal();
        if (owner == null) return -1;
        var window = CreateWindow(title);
        var result = -1;
        var list = new ListBox { ItemsSource = items, SelectedIndex = 0, MaxHeight = 260, MinWidth = 380 };
        var ok = new Button { Content = accept, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
        ok.Classes.Add("accent");
        ok.Click += (_, _) => { result = list.SelectedIndex; window.Close(); };
        var cancel = new Button { Content = Loc.T("common_cancel"), MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
        cancel.Click += (_, _) => window.Close();
        window.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 },
                list,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } }
            }
        };
        await window.ShowDialog(owner);
        return result;
    }

    public static async Task<string?> Prompt(string title, string label, string initial = "")
    {
        var owner = App.ActiveWindow;
        var window = CreateWindow(title);
        string? result = null;
        var box = new TextBox { Text = initial, MinWidth = 320 };
        var ok = new Button { Content = "OK", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
        ok.Classes.Add("accent");
        ok.Click += (_, _) => { result = box.Text ?? ""; window.Close(); };
        var cancel = new Button { Content = Loc.T("common_cancel"), MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
        cancel.Click += (_, _) => window.Close();
        window.Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = label },
                box,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0), Children = { ok, cancel } }
            }
        };
        window.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        if (owner != null) await window.ShowDialog(owner);
        return result;
    }

    static Window CreateWindow(string title) => new()
    {
        Title = title,
        SizeToContent = SizeToContent.WidthAndHeight,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        ShowInTaskbar = false
    };

    public static void OpenFile(string path)
    {
        if (!File.Exists(path)) return;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".png" or ".jpg" or ".jpeg" or ".txt" or ".log" or ".json" or ".toml" or ".cfg" or ".properties")
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception e)
            {
                _ = Error(Loc.T("common_error"), e.Message);
            }
            return;
        }
        RevealInFolder(path);
    }

    public static void RevealInFolder(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                psi.ArgumentList.Add("/select," + path);
                Process.Start(psi);
            }
            else Process.Start(new ProcessStartInfo(Path.GetDirectoryName(path)!) { UseShellExecute = true });
        }
        catch (Exception e)
        {
            _ = Error(Loc.T("common_error"), e.Message);
        }
    }

    public static void OpenPath(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception e)
        {
            _ = Error(Loc.T("common_error"), e.Message);
        }
    }

    public static void OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            _ = Error(Loc.T("common_error"), Loc.T("security_badLink", url));
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception e)
        {
            _ = Error(Loc.T("common_error"), e.Message);
        }
    }
}
