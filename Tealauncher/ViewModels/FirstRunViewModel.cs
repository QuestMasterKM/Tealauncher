using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core;
using Tealauncher.Core.Accounts;

namespace Tealauncher.ViewModels;

public partial class FirstRunViewModel : ViewModelBase
{
    const int LastPage = 4;

    public FirstRunViewModel(MainWindowViewModel main)
    {
        Main = main;
        Appearance = new AppearanceViewModel(main);
        Languages = Loc.Languages.Select(l => new LanguageOption(l.Code, l.Name)).ToList();
        _selectedLanguage = Languages.FirstOrDefault(l => l.Code == Loc.Instance.Language) ?? Languages[0];
        TotalRamMb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024 / 1024;
        _maxMemory = Math.Clamp(TotalRamMb / 2 / 512 * 512, 2048, 8192);
        _showConsole = LauncherSettings.Current.ShowConsoleOnLaunch;
        _nickname = main.SelectedAccount?.Name ?? "";
    }

    public MainWindowViewModel Main { get; }
    public AppearanceViewModel Appearance { get; }
    public IReadOnlyList<LanguageOption> Languages { get; }
    public long TotalRamMb { get; }
    public double MaxRamSlider => Math.Max(2048, Math.Min(TotalRamMb - 1024, 32768));
    public event Action? Finished;
    public bool PrismFound { get; } = Core.Import.PrismImporter.DefaultRoot != null;

    [ObservableProperty] private bool _importPrismAfter = Core.Import.PrismImporter.DefaultRoot != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPage0), nameof(IsPage1), nameof(IsPage2), nameof(IsPage3), nameof(IsPage4), nameof(CanBack), nameof(IsLast), nameof(StepText))]
    private int _page;

    [ObservableProperty] private LanguageOption _selectedLanguage;
    [ObservableProperty] private string _nickname;
    [ObservableProperty] private string _nickError = "";
    [ObservableProperty] private double _maxMemory;
    [ObservableProperty] private bool _showConsole;

    public bool IsPage0 => Page == 0;
    public bool IsPage1 => Page == 1;
    public bool IsPage2 => Page == 2;
    public bool IsPage3 => Page == 3;
    public bool IsPage4 => Page == 4;
    public bool CanBack => Page > 0;
    public bool IsLast => Page == LastPage;
    public string StepText => Loc.T("wizard_step", Page + 1, LastPage + 1);
    public string MemoryText => Loc.T("wizard_memoryValue", (int)MaxMemory, TotalRamMb);

    partial void OnMaxMemoryChanged(double value) => OnPropertyChanged(nameof(MemoryText));

    partial void OnSelectedLanguageChanged(LanguageOption value)
    {
        Loc.Instance.SetLanguage(value.Code);
        LauncherSettings.Current.Language = value.Code;
        LauncherSettings.Save();
        OnPropertyChanged(nameof(StepText));
        OnPropertyChanged(nameof(MemoryText));
        Appearance.Reload();
    }

    [RelayCommand]
    private void Back()
    {
        if (Page > 0) Page--;
    }

    [RelayCommand]
    private void Next()
    {
        if (Page == 1 && !SaveNickname()) return;
        if (Page < LastPage) Page++;
        else Finish();
    }

    [RelayCommand]
    private void SkipNick()
    {
        NickError = "";
        Page = 2;
    }

    bool SaveNickname()
    {
        var name = Nickname.Trim();
        if (name.Length == 0) return true;
        if (!AccountStore.IsValidOfflineName(name))
        {
            NickError = Loc.T("accounts_invalidName");
            return false;
        }
        NickError = "";
        var existing = Main.Accounts.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            existing = AccountStore.CreateOffline(name);
            Main.Accounts.Add(existing);
        }
        Main.SelectedAccount = existing;
        Main.SaveAccounts();
        return true;
    }

    void Finish()
    {
        var s = LauncherSettings.Current;
        s.MaxMemory = (int)MaxMemory;
        s.MinMemory = Math.Min(s.MinMemory, s.MaxMemory);
        s.ShowConsoleOnLaunch = ShowConsole;
        s.FirstRunDone = true;
        LauncherSettings.Save();
        Finished?.Invoke();
    }
}
