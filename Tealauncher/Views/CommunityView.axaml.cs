using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class CommunityView : UserControl
{
    const double TightWidth = 900;

    CommunityViewModel? _vm;
    Window? _window;

    public CommunityView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Classes.Set("tight", e.NewSize.Width < TightWidth);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window != null)
        {
            _window.Activated += OnWindowChanged;
            _window.Deactivated += OnWindowChanged;
        }
        _vm = DataContext as CommunityViewModel;
        UpdateActive();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_window != null)
        {
            _window.Activated -= OnWindowChanged;
            _window.Deactivated -= OnWindowChanged;
            _window = null;
        }
        if (_vm != null) _vm.IsActive = false;
        _vm = null;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty) UpdateActive();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_window != null) _vm = DataContext as CommunityViewModel;
    }

    void OnWindowChanged(object? sender, EventArgs e) => UpdateActive();

    void UpdateActive()
    {
        if (_vm != null) _vm.IsActive = IsVisible && _window is { IsActive: true };
    }

    void OnFindKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _vm?.OpenPlayerCommand.Execute(_vm.Social.AddName);
    }
}
