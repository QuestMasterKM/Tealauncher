using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

#pragma warning disable CS0618
public partial class LayoutEditorWindow : Window
{
    const string Format = "tealauncher-block";

    public LayoutEditorWindow()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    LayoutEditorViewModel? Vm => DataContext as LayoutEditorViewModel;

    void OnClose(object? sender, RoutedEventArgs e) => Close();

    async void OnPalettePressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: PaletteItem item } || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (Vm != null) Vm.SelectedPalette = item;
        var data = new DataObject();
        data.Set(Format, "new:" + item.Type);
        await DragDrop.DoDragDrop(e, data, DragDropEffects.Copy);
    }

    async void OnChipPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: BlockChipViewModel chip } || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is Control source && source.FindAncestorOfType<Button>(true) != null) return;
        var index = chip.Zone.Blocks.IndexOf(chip);
        var data = new DataObject();
        data.Set(Format, $"move:{chip.Zone.Key}:{index}");
        await DragDrop.DoDragDrop(e, data, DragDropEffects.Move);
    }

    static string? ZoneKeyAt(object? source)
    {
        var control = source as Control;
        while (control != null)
        {
            if (control is Border border && border.Classes.Contains("zone") && border.Tag is string key) return key;
            control = control.GetVisualParent() as Control;
        }
        return null;
    }

    void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.Data.Contains(Format) && ZoneKeyAt(e.Source) != null
            ? (e.Data.Get(Format) as string ?? "").StartsWith("move:") ? DragDropEffects.Move : DragDropEffects.Copy
            : DragDropEffects.None;
    }

    void OnDrop(object? sender, DragEventArgs e)
    {
        if (Vm is not { } vm || e.Data.Get(Format) is not string payload) return;
        var zone = ZoneKeyAt(e.Source);
        if (zone == null) return;
        if (payload.StartsWith("new:"))
        {
            vm.AddBlock(payload[4..], zone);
        }
        else if (payload.StartsWith("move:"))
        {
            var parts = payload.Split(':');
            if (parts.Length == 3 && int.TryParse(parts[2], out var index) && vm.FindChip(parts[1], index) is { } chip)
                vm.MoveBlock(chip, zone);
        }
    }
}
#pragma warning restore CS0618
