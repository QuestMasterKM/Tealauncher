using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Appearance;
using Tealauncher.Services;

namespace Tealauncher.ViewModels;

public sealed record PaletteItem(string Type)
{
    public string Name => Loc.T("block_" + Type);
    public string Description => Loc.T("block_" + Type + "_desc");
}

public partial class BlockChipViewModel(LayoutEditorViewModel editor, ZoneViewModel zone, LayoutBlock block) : ViewModelBase
{
    public LayoutBlock Block { get; } = block;
    public ZoneViewModel Zone { get; set; } = zone;
    public string Name => Loc.T("block_" + Block.Type);
    public bool CanConfigure => BlockTypes.Configurable.Contains(Block.Type);
    public string ButtonsSummary => CanConfigure ? string.Join(", ", Views.Blocks.BlockButtons.Labels(Block)) : "";

    [RelayCommand] private void Remove() => editor.Remove(this);
    [RelayCommand] private void Up() => editor.Shift(this, -1);
    [RelayCommand] private void Down() => editor.Shift(this, 1);
    [RelayCommand] private Task Configure() => editor.ConfigureAsync(this);

    public void RefreshSummary() => OnPropertyChanged(nameof(ButtonsSummary));
}

public sealed class ZoneViewModel(string key)
{
    public string Key { get; } = key;
    public string Title => Loc.T("zone_" + Key);
    public ObservableCollection<BlockChipViewModel> Blocks { get; } = [];
}

public partial class LayoutEditorViewModel : ViewModelBase
{
    bool _loading;

    public LayoutEditorViewModel(MainWindowViewModel main, LayoutDefinition source)
    {
        Main = main;
        Palette = BlockTypes.All.Select(t => new PaletteItem(t)).ToList();
        Bases = LayoutManager.All().Select(l => new LayoutOption(l)).ToList();
        Zones = LayoutDefinition.ZoneKeys.ToDictionary(k => k, k => new ZoneViewModel(k));
        _selectedPalette = Palette[0];
        _targetZone = Zones["center"];
        Load(source);
        _selectedBase = Bases.FirstOrDefault(b => b.Definition.Id == source.Id);
    }

    public MainWindowViewModel Main { get; }
    public IReadOnlyList<PaletteItem> Palette { get; }
    public IReadOnlyList<LayoutOption> Bases { get; }
    public Dictionary<string, ZoneViewModel> Zones { get; }
    public ZoneViewModel TopZone => Zones["top"];
    public ZoneViewModel LeftZone => Zones["left"];
    public ZoneViewModel CenterZone => Zones["center"];
    public ZoneViewModel RightZone => Zones["right"];
    public ZoneViewModel BottomZone => Zones["bottom"];
    public IReadOnlyList<ZoneViewModel> ZoneList => Zones.Values.ToList();
    public string? SavedId { get; private set; }

    [ObservableProperty] private LayoutOption? _selectedBase;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private double _leftWidth = 220;
    [ObservableProperty] private double _rightWidth = 210;
    [ObservableProperty] private LayoutDefinition? _previewDefinition;
    [ObservableProperty] private PaletteItem _selectedPalette;
    [ObservableProperty] private ZoneViewModel _targetZone;
    [ObservableProperty] private string _message = "";

    partial void OnSelectedBaseChanged(LayoutOption? value)
    {
        if (value != null && !_loading) Load(value.Definition);
    }

    partial void OnLeftWidthChanged(double value) => Sync();
    partial void OnRightWidthChanged(double value) => Sync();

    void Load(LayoutDefinition source)
    {
        _loading = true;
        foreach (var zone in Zones.Values)
        {
            zone.Blocks.Clear();
            foreach (var block in source.Zone(zone.Key)) zone.Blocks.Add(new BlockChipViewModel(this, zone, block.Clone()));
        }
        Name = source.BuiltIn ? Loc.T("layout_myPrefix") + " " + LayoutManager.DisplayName(source) : source.Name;
        LeftWidth = source.LeftWidth;
        RightWidth = source.RightWidth;
        _loading = false;
        Sync();
    }

    public LayoutDefinition BuildDefinition() => new()
    {
        Id = "draft",
        Name = Name.Trim(),
        LeftWidth = LeftWidth,
        RightWidth = RightWidth,
        Zones = Zones.ToDictionary(z => z.Key, z => z.Value.Blocks.Select(b => b.Block.Clone()).ToList())
    };

    void Sync()
    {
        if (_loading) return;
        PreviewDefinition = BuildDefinition();
    }

    public void AddBlock(string type, string zoneKey, int index = -1)
    {
        if (!Zones.TryGetValue(zoneKey, out var zone)) return;
        var block = new LayoutBlock { Type = type, Buttons = BlockTypes.Configurable.Contains(type) ? BlockTypes.DefaultButtons(type).ToList() : null };
        var chip = new BlockChipViewModel(this, zone, block);
        if (index < 0 || index > zone.Blocks.Count) zone.Blocks.Add(chip);
        else zone.Blocks.Insert(index, chip);
        Sync();
    }

    public void MoveBlock(BlockChipViewModel chip, string zoneKey)
    {
        if (!Zones.TryGetValue(zoneKey, out var zone)) return;
        chip.Zone.Blocks.Remove(chip);
        chip.Zone = zone;
        zone.Blocks.Add(chip);
        Sync();
    }

    public BlockChipViewModel? FindChip(string zoneKey, int index) =>
        Zones.TryGetValue(zoneKey, out var zone) && index >= 0 && index < zone.Blocks.Count ? zone.Blocks[index] : null;

    public void Remove(BlockChipViewModel chip)
    {
        chip.Zone.Blocks.Remove(chip);
        Sync();
    }

    public void Shift(BlockChipViewModel chip, int delta)
    {
        var list = chip.Zone.Blocks;
        var i = list.IndexOf(chip);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= list.Count) return;
        list.Move(i, j);
        Sync();
    }

    public async Task ConfigureAsync(BlockChipViewModel chip)
    {
        var owner = App.ActiveWindow;
        if (owner == null) return;
        var result = await Views.Blocks.BlockButtons.ConfigureAsync(owner, chip.Block);
        if (result == null) return;
        chip.Block.Buttons = result;
        chip.RefreshSummary();
        Sync();
    }

    [RelayCommand]
    private void AddSelected()
    {
        if (SelectedPalette != null && TargetZone != null) AddBlock(SelectedPalette.Type, TargetZone.Key);
    }

    [RelayCommand]
    private void Clear()
    {
        foreach (var zone in Zones.Values) zone.Blocks.Clear();
        Sync();
    }

    [RelayCommand]
    private async Task Save()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            Message = Loc.T("editor_nameRequired");
            return;
        }
        var definition = BuildDefinition();
        if (definition.Zone("center").Count == 0 && definition.Zones.Values.All(z => z.Count == 0))
        {
            await Dialogs.Info(Loc.T("common_error"), Loc.T("editor_empty"));
            return;
        }
        SavedId = LayoutManager.SaveCustom(definition);
        LayoutManager.Apply(LayoutManager.Find(SavedId));
        Message = Loc.T("editor_saved", definition.Name);
    }
}
