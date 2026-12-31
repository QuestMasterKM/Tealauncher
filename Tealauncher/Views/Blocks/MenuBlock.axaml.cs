using Avalonia.Controls;
using Tealauncher.Controls;

namespace Tealauncher.Views.Blocks;

public partial class MenuBlock : UserControl
{
    const double WideWidth = 1120;
    const double TinyWidth = 880;

    public MenuBlock()
    {
        InitializeComponent();
        Logo.Source = BlockFactory.AppIconImage.Value;
        BellHost.Content = BlockFactory.Bell(new AppIcon { Kind = "Bell" });
        BellButton.Flyout = BlockFactory.NotificationsFlyout();
        SizeChanged += (_, e) =>
        {
            Classes.Set("narrow", e.NewSize.Width < WideWidth);
            Classes.Set("tiny", e.NewSize.Width < TinyWidth);
        };
    }
}
