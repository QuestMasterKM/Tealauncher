using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Tealauncher.ViewModels;

namespace Tealauncher.Controls;

public static class InstancePanel
{
    public static readonly AttachedProperty<bool> EnabledProperty =
        AvaloniaProperty.RegisterAttached<Panel, bool>("Enabled", typeof(InstancePanel));

    public static readonly AttachedProperty<bool> ArchiveTargetProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("ArchiveTarget", typeof(InstancePanel));

    const double DragThreshold = 6;

    static ContextMenu? _openMenu;

    public static void TrackMenu(ContextMenu? menu)
    {
        var previous = _openMenu;
        _openMenu = menu;
        if (previous != null && previous != menu) previous.Close();
    }

    sealed class State
    {
        public Point Start;
        public InstanceViewModel? PressedItem;
        public bool PressedWasSelected;
        public bool Ctrl;
        public bool Band;
        public bool Dragging;
        public HashSet<InstanceViewModel> BandBase = [];
        public Border? BandRect;
        public Border? Ghost;
        public OverlayLayer? GhostLayer;
        public InstanceGroupViewModel? HoverGroup;
        public bool HoverArchive;
        public IPointer? Pointer;
    }

    static readonly AttachedProperty<State?> StateProperty =
        AvaloniaProperty.RegisterAttached<Panel, State?>("State", typeof(InstancePanel));

    static InstancePanel()
    {
        EnabledProperty.Changed.AddClassHandler<Panel>((panel, e) =>
        {
            if (e.NewValue is not true) return;
            panel.SetValue(StateProperty, new State());
            panel.Focusable = true;
            panel.Background ??= Brushes.Transparent;
            panel.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, true);
            panel.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, true);
            panel.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel, true);
            panel.AddHandler(InputElement.PointerCaptureLostEvent, OnCaptureLost, RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
            panel.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
        });
    }

    public static bool GetEnabled(Panel panel) => panel.GetValue(EnabledProperty);
    public static void SetEnabled(Panel panel, bool value) => panel.SetValue(EnabledProperty, value);
    public static bool GetArchiveTarget(Control control) => control.GetValue(ArchiveTargetProperty);
    public static void SetArchiveTarget(Control control, bool value) => control.SetValue(ArchiveTargetProperty, value);

    static MainWindowViewModel? MainOf(Panel panel) => panel.DataContext as MainWindowViewModel ?? App.MainWindow?.DataContext as MainWindowViewModel;

    static Control? ItemControl(Panel panel, object? source)
    {
        for (var v = source as Visual; v != null && v != panel; v = v.GetVisualParent())
        {
            if (v is Control c && InstanceMenu.GetEnabled(c) && c.DataContext is InstanceViewModel) return c;
        }
        return null;
    }

    static bool IsInteractive(Panel panel, object? source)
    {
        for (var v = source as Visual; v != null && v != panel; v = v.GetVisualParent())
        {
            if (v is Control c && InstanceMenu.GetEnabled(c)) return false;
            if (v is Button or ToggleButton or ScrollBar or TextBox or MenuItem) return true;
            if (v is Control a && a.DataContext is ArchivedInstanceViewModel) return true;
        }
        return false;
    }

    static InstanceGroupViewModel? GroupAt(Panel panel, object? source)
    {
        for (var v = source as Visual; v != null && v != panel; v = v.GetVisualParent())
        {
            if (v is Control { DataContext: InstanceGroupViewModel g }) return g;
        }
        return null;
    }

    static List<(Control Control, InstanceViewModel Item)> Items(Panel panel) =>
        panel.GetVisualDescendants().OfType<Control>()
            .Where(c => InstanceMenu.GetEnabled(c) && c.DataContext is InstanceViewModel && c.IsEffectivelyVisible)
            .Select(c => (c, (InstanceViewModel)c.DataContext!)).ToList();

    static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Panel panel || panel.GetValue(StateProperty) is not { } state || MainOf(panel) is not { } main) return;
        TrackMenu(null);
        var point = e.GetCurrentPoint(panel);
        var item = ItemControl(panel, e.Source)?.DataContext as InstanceViewModel;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (point.Properties.IsRightButtonPressed)
        {
            if (item != null)
            {
                if (!item.IsSelected) main.SelectOnly(item);
                return;
            }
            if (IsInteractive(panel, e.Source)) return;
            panel.Focus();
            ShowEmptyMenu(panel, main, GroupAt(panel, e.Source));
            e.Handled = true;
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;
        if (item == null && IsInteractive(panel, e.Source)) return;
        panel.Focus();
        state.Start = point.Position;
        state.Ctrl = ctrl;
        state.Pointer = e.Pointer;
        state.Dragging = false;
        state.Band = false;
        if (item != null)
        {
            state.PressedItem = item;
            state.PressedWasSelected = item.IsSelected;
            if (e.ClickCount > 1) return;
            if (shift) main.SelectRange(Items(panel).Select(i => i.Item).Distinct().ToList(), item, ctrl);
            else if (ctrl) main.ToggleSelect(item);
            else if (!item.IsSelected) main.SelectOnly(item);
            return;
        }
        state.PressedItem = null;
        state.Band = true;
        state.BandBase = ctrl || shift ? main.SelectedItems.ToHashSet() : [];
        if (!ctrl && !shift) main.ClearSelection();
        e.Pointer.Capture(panel);
        e.Handled = true;
    }

    static void OnMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not Panel panel || panel.GetValue(StateProperty) is not { } state || MainOf(panel) is not { } main) return;
        if (state.Pointer != e.Pointer) return;
        var props = e.GetCurrentPoint(panel).Properties;
        if (!props.IsLeftButtonPressed)
        {
            if (state.Band || state.Dragging || state.PressedItem != null) Finish(panel, state, main, e, false);
            return;
        }
        var pos = e.GetPosition(panel);
        if (state.Band)
        {
            UpdateBand(panel, state, main, pos);
            AutoScroll(panel, pos);
            e.Handled = true;
            return;
        }
        if (state.PressedItem == null) return;
        if (!state.Dragging)
        {
            var d = pos - state.Start;
            if (Math.Abs(d.X) < DragThreshold && Math.Abs(d.Y) < DragThreshold) return;
            if (state.PressedItem.IsBusy && main.SelectedCount <= 1) return;
            if (!state.PressedItem.IsSelected) main.SelectOnly(state.PressedItem);
            state.Dragging = true;
            e.Pointer.Capture(panel);
            ShowGhost(panel, state, main);
        }
        MoveGhost(panel, state, e);
        UpdateDropTarget(panel, state, main, e);
        e.Handled = true;
    }

    static void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is not Panel panel || panel.GetValue(StateProperty) is not { } state || MainOf(panel) is not { } main) return;
        if (state.Pointer != e.Pointer) return;
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        var handled = state.Band || state.Dragging;
        Finish(panel, state, main, e, true);
        if (handled) e.Handled = true;
    }

    static void OnCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (sender is not Panel panel || panel.GetValue(StateProperty) is not { } state || MainOf(panel) is not { } main) return;
        if (state.Pointer != e.Pointer || (!state.Band && !state.Dragging)) return;
        Cleanup(panel, state, main);
    }

    static void Finish(Panel panel, State state, MainWindowViewModel main, PointerEventArgs e, bool released)
    {
        var dragging = state.Dragging;
        var band = state.Band;
        var pressed = state.PressedItem;
        var targetGroup = state.HoverGroup;
        var targetArchive = state.HoverArchive;
        Cleanup(panel, state, main);
        if (dragging && released)
        {
            var items = main.SelectedItems;
            if (targetArchive) _ = main.ArchiveManyAsync(items);
            else if (targetGroup != null) main.MoveToGroup(items, targetGroup.Key);
            return;
        }
        if (!band && !dragging && released && pressed != null && !state.Ctrl && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && state.PressedWasSelected && main.SelectedCount > 1)
            main.SelectOnly(pressed);
    }

    static void Cleanup(Panel panel, State state, MainWindowViewModel main)
    {
        if (state.BandRect != null)
        {
            panel.Children.Remove(state.BandRect);
            state.BandRect = null;
        }
        if (state.Ghost != null)
        {
            state.GhostLayer?.Children.Remove(state.Ghost);
            state.Ghost = null;
            state.GhostLayer = null;
        }
        if (state.HoverGroup != null) state.HoverGroup.IsDropTarget = false;
        main.IsArchiveDropTarget = false;
        state.HoverGroup = null;
        state.HoverArchive = false;
        var pointer = state.Pointer;
        var wasCapturing = state.Band || state.Dragging;
        state.Band = false;
        state.Dragging = false;
        state.PressedItem = null;
        state.Pointer = null;
        if (wasCapturing && pointer?.Captured == panel) pointer.Capture(null);
    }

    static void UpdateBand(Panel panel, State state, MainWindowViewModel main, Point pos)
    {
        var rect = new Rect(state.Start, pos).Normalize();
        if (state.BandRect == null)
        {
            if (rect.Width < 3 && rect.Height < 3) return;
            state.BandRect = new Border
            {
                IsHitTestVisible = false,
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                ZIndex = 100
            };
            state.BandRect.Bind(Border.BorderBrushProperty, state.BandRect.GetResourceObservable("AccentBrush"));
            state.BandRect.Bind(Border.BackgroundProperty, state.BandRect.GetResourceObservable("AccentBrush", o => o is ISolidColorBrush b ? new SolidColorBrush(b.Color, 0.18) : Brushes.Transparent));
            panel.Children.Add(state.BandRect);
        }
        state.BandRect.Margin = new Thickness(rect.X, rect.Y, 0, 0);
        state.BandRect.Width = rect.Width;
        state.BandRect.Height = rect.Height;
        var hit = new List<InstanceViewModel>();
        foreach (var (control, item) in Items(panel))
        {
            var origin = control.TranslatePoint(new Point(0, 0), panel);
            if (origin == null) continue;
            if (new Rect(origin.Value, control.Bounds.Size).Intersects(rect)) hit.Add(item);
        }
        main.SetSelection(hit, state.BandBase.Count > 0, state.BandBase);
    }

    static void AutoScroll(Panel panel, Point pos)
    {
        var scroll = panel.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (scroll == null) return;
        const double edge = 24;
        var top = scroll.TranslatePoint(new Point(0, 0), panel)?.Y ?? 0;
        var bottom = top + scroll.Bounds.Height;
        if (pos.Y < top + edge) scroll.Offset = scroll.Offset.WithY(Math.Max(0, scroll.Offset.Y - 12));
        else if (pos.Y > bottom - edge) scroll.Offset = scroll.Offset.WithY(scroll.Offset.Y + 12);
    }

    static void ShowGhost(Panel panel, State state, MainWindowViewModel main)
    {
        if (TopLevel.GetTopLevel(panel) is not { } top || OverlayLayer.GetOverlayLayer(top) is not { } layer) return;
        var count = main.SelectedCount;
        var text = count > 1 ? Loc.T("drag_many", count) : state.PressedItem?.Name ?? "";
        var ghost = new Border
        {
            IsHitTestVisible = false,
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Opacity = 0.92,
            Child = new TextBlock { Text = text, FontWeight = FontWeight.SemiBold }
        };
        ghost.Bind(Border.BackgroundProperty, ghost.GetResourceObservable("PanelBrush"));
        ghost.Bind(Border.BorderBrushProperty, ghost.GetResourceObservable("AccentBrush"));
        layer.Children.Add(ghost);
        state.Ghost = ghost;
        state.GhostLayer = layer;
    }

    static void MoveGhost(Panel panel, State state, PointerEventArgs e)
    {
        if (state.Ghost == null || state.GhostLayer == null) return;
        var p = e.GetPosition(state.GhostLayer);
        Canvas.SetLeft(state.Ghost, p.X + 14);
        Canvas.SetTop(state.Ghost, p.Y + 10);
    }

    static void UpdateDropTarget(Panel panel, State state, MainWindowViewModel main, PointerEventArgs e)
    {
        InstanceGroupViewModel? group = null;
        var archive = false;
        if (TopLevel.GetTopLevel(panel) is { } top && top.InputHitTest(e.GetPosition(top)) is Visual hit)
        {
            for (var v = hit; v != null; v = v.GetVisualParent())
            {
                if (v is Control c && GetArchiveTarget(c))
                {
                    archive = true;
                    break;
                }
                if (v is Control { DataContext: InstanceGroupViewModel g })
                {
                    group = g;
                    break;
                }
                if (v is Control { DataContext: MainWindowViewModel }) break;
            }
        }
        if (group != null && main.SelectedItems.All(i => i.Config.Group == group.Key)) group = null;
        if (state.HoverGroup != group)
        {
            if (state.HoverGroup != null) state.HoverGroup.IsDropTarget = false;
            if (group != null) group.IsDropTarget = true;
            state.HoverGroup = group;
        }
        state.HoverArchive = archive;
        main.IsArchiveDropTarget = archive;
    }

    static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not Panel panel || MainOf(panel) is not { } main || e.Handled) return;
        if (e.Source is TextBox) return;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (ctrl && e.Key == Key.A)
        {
            main.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && main.SelectedCount > 0)
        {
            _ = main.DeleteManyAsync(main.SelectedItems);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && main.SelectedCount > 1)
        {
            if (main.Selected != null) main.SelectOnly(main.Selected);
            e.Handled = true;
        }
    }

    static MenuItem Item(string key, Action action, params object[] args)
    {
        var item = new MenuItem { Header = Loc.T(key, args) };
        item.Click += (_, _) => action();
        return item;
    }

    static void ShowEmptyMenu(Panel panel, MainWindowViewModel main, InstanceGroupViewModel? group)
    {
        var menu = new ContextMenu();
        var key = group?.Key;
        menu.Items.Add(Item("menu_newInstance", () => _ = main.AddInstanceToGroupAsync(key)));
        menu.Items.Add(Item("menu_newFolder", () => _ = main.CreateFolderAsync()));
        if (group is { IsFolder: true })
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("menu_renameFolder", () => _ = main.RenameFolderAsync(group.Key)));
            menu.Items.Add(Item("menu_deleteFolder", () => _ = main.DeleteFolderAsync(group.Key)));
        }
        if (main.SelectedCount > 1)
        {
            menu.Items.Add(new Separator());
            foreach (var extra in SelectionItems(main)) menu.Items.Add(extra);
        }
        TrackMenu(menu);
        menu.Open(panel);
    }

    public static List<Control> SelectionItems(MainWindowViewModel main)
    {
        var items = main.SelectedItems;
        var result = new List<Control>
        {
            new MenuItem { Header = Loc.T("menu_selected", items.Count), IsEnabled = false }
        };
        var move = new MenuItem { Header = Loc.T("menu_moveTo") };
        move.Items.Add(Item("main_noGroup", () => main.MoveToGroup(items, "")));
        foreach (var g in main.AllGroupNames)
        {
            var name = g;
            var mi = new MenuItem { Header = name };
            mi.Click += (_, _) => main.MoveToGroup(items, name);
            move.Items.Add(mi);
        }
        move.Items.Add(new Separator());
        move.Items.Add(Item("menu_newFolderDots", () => _ = main.MoveToNewFolderAsync(items)));
        result.Add(move);
        result.Add(Item("menu_archive", () => _ = main.ArchiveManyAsync(items)));
        result.Add(new Separator());
        result.Add(Item("menu_deleteSelected", () => _ = main.DeleteManyAsync(items)));
        return result;
    }
}
