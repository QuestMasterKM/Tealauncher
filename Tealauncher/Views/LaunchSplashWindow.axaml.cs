using Avalonia.Controls;

namespace Tealauncher.Views;

public partial class LaunchSplashWindow : Window
{
    public LaunchSplashWindow()
    {
        InitializeComponent();
    }

    public LaunchSplashWindow(string instanceName) : this()
    {
        TitleText.Text = Loc.T("splash_title", instanceName);
    }
}
