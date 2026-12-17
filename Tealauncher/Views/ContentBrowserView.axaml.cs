using Avalonia.Controls;
using Avalonia.Interactivity;
using Tealauncher.Services;

namespace Tealauncher.Views;

public partial class ContentBrowserView : UserControl
{
    public ContentBrowserView()
    {
        InitializeComponent();
    }

    void OnOpenCurseForgeConsole(object? sender, RoutedEventArgs e) => Dialogs.OpenUrl("https://console.curseforge.com/");
}
