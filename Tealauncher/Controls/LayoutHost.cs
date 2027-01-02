using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using LayoutManager = Tealauncher.Appearance.LayoutManager;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Tealauncher.Appearance;
using Tealauncher.ViewModels;
using Tealauncher.Views.Blocks;

namespace Tealauncher.Controls;

public sealed class LayoutHost : ContentControl
{
    const double WideWidth = 1240;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Classes.Set("compact", e.NewSize.Width < WideWidth);
    }

    public static readonly StyledProperty<LayoutDefinition?> DefinitionProperty =
        AvaloniaProperty.Register<LayoutHost, LayoutDefinition?>(nameof(Definition));

    public LayoutDefinition? Definition
    {
        get => GetValue(DefinitionProperty);
        set => SetValue(DefinitionProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        LayoutManager.Changed += Rebuild;
        Rebuild();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        LayoutManager.Changed -= Rebuild;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DefinitionProperty || change.Property == DataContextProperty) Rebuild();
    }

    public void Rebuild()
    {
        if (DataContext is not MainWindowViewModel vm || VisualRoot == null)
        {
            Content = null;
            return;
        }
        var layout = Definition ?? LayoutManager.Current;
        var root = new DockPanel();

        var top = BuildBar(layout.Zone("top"), vm, "toolbar");
        if (top != null)
        {
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);
        }
        var bottom = BuildBar(layout.Zone("bottom"), vm, "statusbar");
        if (bottom != null)
        {
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);
        }
        var body = new DockPanel();
        var left = BuildColumn(layout.Zone("left"), vm, layout.LeftWidth, new Thickness(0, 0, 1, 0));
        if (left != null)
        {
            DockPanel.SetDock(left, Dock.Left);
            body.Children.Add(left);
        }
        var right = BuildColumn(layout.Zone("right"), vm, layout.RightWidth, new Thickness(1, 0, 0, 0));
        if (right != null)
        {
            DockPanel.SetDock(right, Dock.Right);
            body.Children.Add(right);
        }
        body.Children.Add(BuildStack(layout.Zone("center"), vm));
        if (layout.Zone("top").Any(b => b.Type == "menu"))
        {
            var community = new Views.CommunityView { DataContext = vm.Community };
            community.Bind(IsVisibleProperty, new Binding(nameof(MainWindowViewModel.CommunityOpen)) { Source = vm });
            body.Bind(IsVisibleProperty, new Binding("!" + nameof(MainWindowViewModel.CommunityOpen)) { Source = vm });
            root.Children.Add(new Panel { Children = { body, community } });
        }
        else root.Children.Add(body);

        var background = new Border();
        background.Bind(Border.BackgroundProperty, background.GetResourceObservable("BackgroundImageBrush"));
        Content = new Panel { Children = { background, root } };
    }

    static Control? BuildBar(List<LayoutBlock> blocks, MainWindowViewModel vm, string cssClass)
    {
        if (blocks.Count == 0) return null;
        var grid = new Grid();
        var column = 0;
        foreach (var block in blocks)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(block.Type == "spacer" || BlockTypes.Fill.Contains(block.Type) ? GridLength.Star : GridLength.Auto));
            var control = BlockFactory.Create(block, vm, Orientation.Horizontal);
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, column++);
            grid.Children.Add(control);
        }
        var border = new Border { Child = grid };
        border.Classes.Add(cssClass);
        if (blocks.Any(b => b.Type == "menu")) border.Classes.Add("flush");
        return border;
    }

    static Control? BuildColumn(List<LayoutBlock> blocks, MainWindowViewModel vm, double width, Thickness borderThickness)
    {
        if (blocks.Count == 0) return null;
        var border = new Border { Width = Math.Max(48, width), Child = BuildStack(blocks, vm), BorderThickness = borderThickness };
        border.Classes.Add("sidepanel");
        border.BorderThickness = borderThickness;
        return border;
    }

    static Control BuildStack(List<LayoutBlock> blocks, MainWindowViewModel vm)
    {
        var grid = new Grid();
        var row = 0;
        var anyFill = blocks.Any(b => BlockTypes.Fill.Contains(b.Type));
        foreach (var block in blocks)
        {
            var fill = BlockTypes.Fill.Contains(block.Type);
            grid.RowDefinitions.Add(new RowDefinition(fill ? GridLength.Star : GridLength.Auto));
            var control = BlockFactory.Create(block, vm, Orientation.Vertical);
            Grid.SetRow(control, row++);
            grid.Children.Add(control);
        }
        if (!anyFill) grid.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        return grid;
    }
}

public static class BlockFactory
{
    public static Control Create(LayoutBlock block, MainWindowViewModel vm, Orientation orientation)
    {
        Control control = block.Type switch
        {
            "menu" => new MenuBlock(),
            "packs" => new PacksBlock(),
            "packPanel" => new PackPanelBlock(),
            "title" => Title(),
            "toolbar" => Buttons(block, vm, orientation == Orientation.Horizontal ? Orientation.Horizontal : Orientation.Vertical, false),
            "actions" => Buttons(block, vm, orientation == Orientation.Horizontal ? Orientation.Horizontal : Orientation.Vertical, false),
            "navRail" => Rail(block, vm, orientation),
            "account" => new AccountBlock(),
            "spacer" => new Panel(),
            "instanceGrid" => new InstanceGridBlock(),
            "instanceCards" => new InstanceCardsBlock(),
            "instanceList" => new InstanceListBlock(),
            "details" => new DetailsBlock(),
            "hero" => new HeroBlock(),
            "playBar" => new PlayBarBlock(),
            "playButton" => PlayButton(),
            "instanceSelector" => InstanceSelector(),
            "status" => new StatusBlock(),
            _ => new TextBlock { Text = block.Type }
        };
        control.DataContext = vm;
        return control;
    }

    public static readonly Lazy<Bitmap> AppIconImage = new(() =>
    {
        using var stream = AssetLoader.Open(new Uri("avares://Tealauncher/Assets/icon.png"));
        return Bitmap.DecodeToWidth(stream, 102);
    });

    static Control Title()
    {
        var image = new Image { Width = 26, Height = 26, Source = AppIconImage.Value };
        var text = new TextBlock { Text = "Tealauncher", FontSize = 16, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(6, 2, 14, 2), Children = { image, text } };
    }

    public static IEnumerable<string> ButtonIds(LayoutBlock block)
    {
        var ids = (block.Buttons ?? BlockTypes.DefaultButtons(block.Type).ToList()).Where(ActionRegistry.All.ContainsKey).ToList();
        if (block.Type is "toolbar" or "navRail" && !ids.Contains("notifications"))
        {
            var at = ids.IndexOf("admin");
            ids.Insert(at < 0 ? ids.Count : at, "notifications");
        }
        if (block.Type is "toolbar" or "navRail" && !ids.Contains("admin")) ids.Add("admin");
        return ids;
    }

    static Control Buttons(LayoutBlock block, MainWindowViewModel vm, Orientation orientation, bool iconOnly)
    {
        var panel = new StackPanel { Orientation = orientation, Spacing = 2, Margin = orientation == Orientation.Vertical ? new Thickness(8, 6) : new Thickness(0) };
        foreach (var id in ButtonIds(block))
        {
            var action = ActionRegistry.All[id];
            var button = new Button { Command = action.Command(vm) };
            button.Classes.Add(orientation == Orientation.Vertical ? "side" : "tool");
            var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            label.Bind(TextBlock.TextProperty, new Binding(nameof(LocItem.Value)) { Source = new LocItem(action.LabelKey) });
            button.Bind(Avalonia.Automation.AutomationProperties.NameProperty, new Binding(nameof(LocItem.Value)) { Source = new LocItem(action.LabelKey) });
            if (orientation == Orientation.Horizontal && id is "folders" or "appearance" or "settings" or "help" or "notifications")
            {
                label.Classes.Add("wideonly");
                button.Bind(ToolTip.TipProperty, new Binding(nameof(LocItem.Value)) { Source = new LocItem(action.LabelKey) });
            }
            button.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { id == "notifications" ? Bell(new AppIcon { Kind = action.Icon }) : new AppIcon { Kind = action.Icon }, label }
            };
            if (action.EnabledPath != null)
                button.Bind(InputElement.IsEnabledProperty, new Binding(action.EnabledPath) { Source = vm, FallbackValue = false });
            if (action.VisiblePath != null)
                button.Bind(Visual.IsVisibleProperty, new Binding(action.VisiblePath) { Source = vm, FallbackValue = false });
            if (id == "folders") button.Flyout = FoldersMenu(vm);
            if (id == "notifications") button.Flyout = NotificationsFlyout();
            panel.Children.Add(button);
        }
        return panel;
    }

    static Control Rail(LayoutBlock block, MainWindowViewModel vm, Orientation orientation)
    {
        var panel = new StackPanel
        {
            Orientation = orientation == Orientation.Horizontal ? Orientation.Horizontal : Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8)
        };
        panel.Children.Add(new Image
        {
            Width = 34,
            Height = 34,
            Margin = new Thickness(0, 0, 0, 10),
            Source = AppIconImage.Value
        });
        foreach (var id in ButtonIds(block))
        {
            var action = ActionRegistry.All[id];
            var icon = new AppIcon { Kind = action.Icon, Width = 22, Height = 22 };
            var button = new Button { Command = action.Command(vm), Content = id == "notifications" ? Bell(icon) : icon };
            button.Classes.Add("rail");
            var tip = new TextBlock();
            tip.Bind(TextBlock.TextProperty, new Binding(nameof(LocItem.Value)) { Source = new LocItem(action.LabelKey) });
            ToolTip.SetTip(button, tip);
            button.Bind(Avalonia.Automation.AutomationProperties.NameProperty, new Binding(nameof(LocItem.Value)) { Source = new LocItem(action.LabelKey) });
            if (action.EnabledPath != null)
                button.Bind(InputElement.IsEnabledProperty, new Binding(action.EnabledPath) { Source = vm, FallbackValue = false });
            if (action.VisiblePath != null)
                button.Bind(Visual.IsVisibleProperty, new Binding(action.VisiblePath) { Source = vm, FallbackValue = false });
            if (id == "folders") button.Flyout = FoldersMenu(vm);
            if (id == "notifications") button.Flyout = NotificationsFlyout();
            panel.Children.Add(button);
        }
        return panel;
    }

    public static Control Bell(AppIcon icon)
    {
        var center = Services.NotificationCenter.Instance;
        var text = new TextBlock { FontSize = 9, FontWeight = FontWeight.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        text.Bind(TextBlock.TextProperty, new Binding(nameof(Services.NotificationCenter.BadgeText)) { Source = center });
        var badge = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#E53935")),
            CornerRadius = new CornerRadius(7),
            MinWidth = 14,
            Height = 14,
            Padding = new Thickness(3, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -6, -8, 0),
            IsHitTestVisible = false,
            Child = text
        };
        badge.Bind(Visual.IsVisibleProperty, new Binding(nameof(Services.NotificationCenter.HasUnread)) { Source = center });
        return new Panel { Children = { icon, badge } };
    }

    public static FlyoutBase NotificationsFlyout()
    {
        var view = new Views.NotificationsView();
        var flyout = new Flyout { Content = view, Placement = PlacementMode.BottomEdgeAlignedRight };
        view.Navigated += () => flyout.Hide();
        flyout.Opened += (_, _) => Services.NotificationCenter.Instance.RefreshTimes();
        flyout.Closed += (_, _) => Services.NotificationCenter.Instance.MarkAllRead();
        return flyout;
    }

    public static FlyoutBase FoldersMenu(MainWindowViewModel vm)
    {
        MenuItem Item(string key, System.Windows.Input.ICommand command)
        {
            var item = new MenuItem { Command = command };
            item.Bind(MenuItem.HeaderProperty, new Binding(nameof(LocItem.Value)) { Source = new LocItem(key) });
            return item;
        }
        var flyout = new MenuFlyout();
        flyout.Items.Add(Item("main_folderInstances", vm.OpenInstancesFolderCommand));
        flyout.Items.Add(Item("main_folderRoot", vm.OpenRootFolderCommand));
        flyout.Items.Add(Item("main_folderJava", vm.OpenJavaFolderCommand));
        flyout.Items.Add(new Separator());
        flyout.Items.Add(Item("main_reload", vm.ReloadInstancesCommand));
        return flyout;
    }

    static Control PlayButton()
    {
        var button = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(10, 8) };
        button.Classes.Add("play");
        button.Bind(ContentControl.ContentProperty, new Binding(nameof(MainWindowViewModel.PlayButtonText)));
        button.Bind(Button.CommandProperty, new Binding(nameof(MainWindowViewModel.PlayOrStopCommand)));
        button.Bind(InputElement.IsEnabledProperty, new Binding(nameof(MainWindowViewModel.CanPlay)));
        return button;
    }

    static Control InstanceSelector()
    {
        var combo = new ComboBox { MinWidth = 220, Margin = new Thickness(6, 4) };
        combo.Bind(ItemsControl.ItemsSourceProperty, new Binding(nameof(MainWindowViewModel.InstanceList)));
        combo.Bind(SelectingItemsControl.SelectedItemProperty, new Binding(nameof(MainWindowViewModel.Selected)) { Mode = BindingMode.TwoWay });
        combo.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<InstanceViewModel>((i, _) =>
            new TextBlock { [!TextBlock.TextProperty] = new Binding(nameof(InstanceViewModel.Name)) });
        return combo;
    }
}
