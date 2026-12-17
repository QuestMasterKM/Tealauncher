using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Tealauncher.Views;

namespace Tealauncher.Services;

public interface IOverlayGuard
{
    bool HasUnsavedChanges { get; }
    bool CanSave { get; }
    void Save();
}

public static class OverlayHost
{
    const double Margin = 16;
    const double HeaderHeight = 38;

    public static readonly AttachedProperty<bool> DismissibleProperty =
        AvaloniaProperty.RegisterAttached<Window, bool>("Dismissible", typeof(OverlayHost), true);

    static readonly AttachedProperty<bool> AppliedProperty =
        AvaloniaProperty.RegisterAttached<Window, bool>("Applied", typeof(OverlayHost));

    public static void SetDismissible(Window window, bool value) => window.SetValue(DismissibleProperty, value);

    public static bool GetDismissible(Window window) => window.GetValue(DismissibleProperty);

    public static void Init() => WindowBase.OwnerProperty.Changed.AddClassHandler<Window>((w, _) => Apply(w));

    static void Apply(Window w)
    {
        if (w.Owner is not Window owner || w.GetValue(AppliedProperty)) return;
        if (!Core.LauncherSettings.Current.OverlayWindows) return;
        if (w is MainWindow or InstanceWindow or InstallerWindow or UninstallWindow or LaunchSplashWindow) return;
        if (owner is InstallerWindow or UninstallWindow or LaunchSplashWindow || !owner.IsVisible) return;
        w.SetValue(AppliedProperty, true);

        var autoWidth = w.SizeToContent.HasFlag(SizeToContent.Width) || double.IsNaN(w.Width);
        var autoHeight = w.SizeToContent.HasFlag(SizeToContent.Height) || double.IsNaN(w.Height);
        var wantWidth = w.Width;
        var wantHeight = w.Height;
        var background = w.Background ?? Brushes.Black;
        var content = w.Content as Control;
        w.Content = null;

        var title = new TextBlock
        {
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16, 0, 8, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            [!TextBlock.TextProperty] = w[!Window.TitleProperty]
        };
        var close = new Button
        {
            Content = "✕",
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(14, 6),
            VerticalAlignment = VerticalAlignment.Stretch,
            CornerRadius = new CornerRadius(0),
            Focusable = false,
            IsVisible = GetDismissible(w)
        };
        close.Click += (_, _) => RequestClose(w);
        Grid.SetColumn(close, 1);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Height = HeaderHeight, Background = new SolidColorBrush(Color.Parse("#1A000000")) };
        header.Children.Add(title);
        header.Children.Add(close);
        DockPanel.SetDock(header, Dock.Top);
        var dock = new DockPanel();
        dock.Children.Add(header);
        if (content != null)
        {
            dock.Children.Add(autoHeight
                ? new ScrollViewer { Content = content, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }
                : content);
        }

        var inner = new Border { Background = background, CornerRadius = new CornerRadius(14), ClipToBounds = true, Child = dock };
        var card = new Border
        {
            CornerRadius = new CornerRadius(14),
            BorderBrush = new SolidColorBrush(Color.Parse("#30FFFFFF")),
            BorderThickness = new Thickness(1),
            BoxShadow = BoxShadows.Parse("0 14 44 0 #99000000"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = inner,
            Opacity = 0,
            RenderTransform = TransformOperations.Parse("scale(0.96)"),
            Transitions =
            [
                new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(170) },
                new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(200), Easing = new CubicEaseOut() }
            ]
        };
        var dim = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#73000000")),
            Opacity = 0,
            Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(170) }]
        };
        dim.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            RequestClose(w);
        };
        var root = new Panel();
        root.Children.Add(dim);
        root.Children.Add(card);

        w.SizeToContent = SizeToContent.Manual;
        w.MinWidth = 0;
        w.MinHeight = 0;
        w.MaxWidth = double.PositiveInfinity;
        w.MaxHeight = double.PositiveInfinity;
        w.CanResize = false;
        w.ShowInTaskbar = false;
        w.SystemDecorations = SystemDecorations.None;
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        w.Background = Brushes.Transparent;
        w.Content = root;

        void Sync()
        {
            var size = owner.ClientSize;
            if (size.Width <= 0 || size.Height <= 0) return;
            w.Width = size.Width;
            w.Height = size.Height;
            w.Position = owner.PointToScreen(new Point(0, 0));
            var maxWidth = Math.Max(240, size.Width - Margin * 2);
            var maxHeight = Math.Max(180, size.Height - Margin * 2);
            card.MaxWidth = maxWidth;
            card.MaxHeight = maxHeight;
            card.Width = autoWidth ? double.NaN : Math.Min(wantWidth, maxWidth);
            card.Height = autoHeight ? double.NaN : Math.Min(wantHeight + HeaderHeight, maxHeight);
        }

        Sync();
        EventHandler<PixelPointEventArgs> moved = (_, _) => Sync();
        owner.PositionChanged += moved;
        var sizeSubscription = owner.GetObservable(TopLevel.ClientSizeProperty).Subscribe(new SizeObserver(Sync));
        w.Opened += (_, _) =>
        {
            Sync();
            Dispatcher.UIThread.Post(() =>
            {
                dim.Opacity = 1;
                card.Opacity = 1;
                card.RenderTransform = TransformOperations.Parse("scale(1)");
            }, DispatcherPriority.Background);
        };
        w.Closed += (_, _) =>
        {
            owner.PositionChanged -= moved;
            sizeSubscription.Dispose();
        };
        w.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape || e.Handled) return;
            e.Handled = true;
            RequestClose(w);
        });
    }

    static async void RequestClose(Window w)
    {
        if (!GetDismissible(w)) return;
        var guard = w as IOverlayGuard ?? w.DataContext as IOverlayGuard;
        if (guard is { HasUnsavedChanges: true })
        {
            if (guard.CanSave)
            {
                var choice = await Dialogs.Choice(Loc.T("overlay_unsavedTitle"), Loc.T("overlay_unsavedText"), Loc.T("overlay_save"), Loc.T("overlay_discard"), Loc.T("common_cancel"));
                if (choice == 0) guard.Save();
                else if (choice != 1) return;
            }
            else
            {
                var choice = await Dialogs.Choice(Loc.T("overlay_unsavedTitle"), Loc.T("overlay_discardText"), Loc.T("overlay_close"), Loc.T("common_cancel"));
                if (choice != 0) return;
            }
        }
        w.Close();
    }

    sealed class SizeObserver(Action action) : IObserver<Size>
    {
        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(Size value) => action();
    }
}
