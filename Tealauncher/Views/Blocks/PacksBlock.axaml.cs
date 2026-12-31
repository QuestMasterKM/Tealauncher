using Avalonia;
using Avalonia.Controls;
using Tealauncher.Controls;
using Tealauncher.ViewModels;

namespace Tealauncher.Views.Blocks;

public partial class PacksBlock : UserControl
{
    public PacksBlock()
    {
        InitializeComponent();
        SizeChanged += (_, e) => SearchBox.Width = Math.Clamp(e.NewSize.Width - TopButtons.DesiredSize.Width - 60, 80, 230);
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm) FoldersButton.Flyout = BlockFactory.FoldersMenu(vm);
        };
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (DataContext is MainWindowViewModel vm) vm.PackSearch = "";
    }
}
