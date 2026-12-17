using Avalonia.Controls;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class FirstRunWindow : Window
{
    public FirstRunWindow()
    {
        InitializeComponent();
    }

    public event Action? Finished;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is FirstRunViewModel vm) vm.Finished += () => Finished?.Invoke();
    }
}
