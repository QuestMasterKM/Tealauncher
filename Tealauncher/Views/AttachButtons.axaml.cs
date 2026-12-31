using Avalonia.Controls;
using Avalonia.Interactivity;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class AttachButtons : UserControl
{
    public AttachButtons()
    {
        InitializeComponent();
    }

    void OnPacksOpening(object? sender, EventArgs e) => (DataContext as AttachmentsViewModel)?.RefreshPacks();

    void OnPackPicked(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is InstanceViewModel pack) (DataContext as AttachmentsViewModel)?.PickPackCommand.Execute(pack);
        PackButton.Flyout?.Hide();
    }
}
