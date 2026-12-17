using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Tealauncher.Services;

namespace Tealauncher.Views;

public partial class MainWindow : Window
{
    int _toastId;

    public MainWindow()
    {
        InitializeComponent();
    }

    public async void ShowToast(string text)
    {
        var id = ++_toastId;
        ToastText.Text = text;
        Toast.Opacity = 0;
        Toast.IsVisible = true;
        await Dispatcher.UIThread.InvokeAsync(() => Toast.Opacity = 1, DispatcherPriority.Background);
        await Task.Delay(3000);
        if (id != _toastId) return;
        Toast.Opacity = 0;
        await Task.Delay(300);
        if (id == _toastId) Toast.IsVisible = false;
    }

    public void ShowNotification(NotificationItem item, Action onClick)
    {
        var card = new NotificationCard { DataContext = item, IsToast = true };
        var body = new Border
        {
            Child = card,
            Padding = new Thickness(14, 12),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            ClipToBounds = false
        };
        body.Bind(Border.BackgroundProperty, body.GetResourceObservable("PanelBrush"));
        body.Bind(Border.BorderBrushProperty, body.GetResourceObservable("BorderSoftBrush"));
        var stripe = new Border
        {
            Width = 4,
            CornerRadius = new CornerRadius(12, 0, 0, 12),
            Background = item.Color,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            IsHitTestVisible = false
        };
        var root = new Panel
        {
            Children = { body, stripe },
            Opacity = 0,
            RenderTransform = TransformOperations.Parse("translateX(40px)"),
            Cursor = new Cursor(StandardCursorType.Hand),
            Effect = new DropShadowEffect { BlurRadius = 18, OffsetX = 0, OffsetY = 4, Opacity = 0.45, Color = Colors.Black },
            Transitions =
            [
                new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(220) },
                new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(220) }
            ]
        };
        var closed = false;
        async void Close()
        {
            if (closed) return;
            closed = true;
            root.Opacity = 0;
            root.RenderTransform = TransformOperations.Parse("translateX(40px)");
            await Task.Delay(240);
            NotifyHost.Children.Remove(root);
        }
        card.CloseRequested += Close;
        root.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left || e.Handled) return;
            Close();
            onClick();
        };
        card.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { DataContext: NotificationButton }) Dispatcher.UIThread.Post(Close);
        }, RoutingStrategies.Bubble, true);
        NotifyHost.Children.Add(root);
        while (NotifyHost.Children.Count > 4) NotifyHost.Children.RemoveAt(0);
        Dispatcher.UIThread.Post(() =>
        {
            root.Opacity = 1;
            root.RenderTransform = TransformOperations.Parse("translateX(0px)");
        }, DispatcherPriority.Background);
        var hovered = false;
        root.PointerEntered += (_, _) => hovered = true;
        root.PointerExited += (_, _) => hovered = false;
        _ = AutoClose();
        async Task AutoClose()
        {
            var left = item.HasButtons ? 15000 : 8000;
            while (left > 0 && !closed)
            {
                await Task.Delay(250);
                if (!hovered) left -= 250;
            }
            Close();
        }
    }
}
