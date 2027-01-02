using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tealauncher.Core.Accounts;

namespace Tealauncher.ViewModels;

public partial class AccountsViewModel(MainWindowViewModel main) : ViewModelBase, Services.IOverlayGuard
{
    public MainWindowViewModel Main { get; } = main;
    public System.Collections.ObjectModel.ObservableCollection<Account> Accounts => Main.Accounts;

    [ObservableProperty] private Account? _selected = main.SelectedAccount;
    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private string _socialName = "";
    [ObservableProperty] private string _socialPassword = "";
    [ObservableProperty] private string _socialPassword2 = "";
    [ObservableProperty] private string _socialEmail = "";
    [ObservableProperty] private bool _isRegister;
    [ObservableProperty] private bool _socialBusy;
    [ObservableProperty] private string _socialError = "";
    [ObservableProperty] private bool _isForgot;
    [ObservableProperty] private bool _needVerify;
    [ObservableProperty] private string _verifyLogin = "";
    [ObservableProperty] private string _verifyCode = "";

    public event Action<string>? LoggedIn;

    public bool HasUnsavedChanges => NeedVerify || IsForgot && CodeSent;
    public bool CanSave => false;

    public void Save()
    {
    }

    partial void OnNeedVerifyChanged(bool value) => RaiseForgot();

    [RelayCommand]
    private async Task Verify()
    {
        if (VerifyCode.Trim().Length != 6)
        {
            SocialError = Loc.T("social_err_bad_code");
            return;
        }
        SocialBusy = true;
        SocialError = "";
        try
        {
            var (token, username) = await Core.Social.SocialApi.VerifyAsync(VerifyLogin, VerifyCode.Trim());
            AddSocialAccount(username, token);
            NeedVerify = false;
            VerifyCode = "";
            SocialInfo = Loc.T("social_verified", username);
        }
        catch (Core.Social.SocialException e)
        {
            SocialError = e.Message;
        }
        finally
        {
            SocialBusy = false;
        }
    }

    [RelayCommand]
    private async Task ResendVerify()
    {
        SocialBusy = true;
        SocialError = "";
        try
        {
            await Core.Social.SocialApi.ResendVerifyAsync(VerifyLogin);
            SocialInfo = Loc.T("social_codeResent");
        }
        catch (Core.Social.SocialException e)
        {
            SocialError = e.Message;
        }
        finally
        {
            SocialBusy = false;
        }
    }

    [RelayCommand]
    private void CancelVerify()
    {
        NeedVerify = false;
        SocialInfo = "";
    }
    [ObservableProperty] private bool _codeSent;
    [ObservableProperty] private string _resetCode = "";
    [ObservableProperty] private string _socialInfo = "";

    public bool ShowAuthForm => !IsForgot && !NeedVerify;
    public bool ShowForgotStep1 => IsForgot && !CodeSent;
    public bool ShowForgotStep2 => IsForgot && CodeSent;
    public bool ShowForgotLink => IsLogin && !IsForgot && !NeedVerify;

    partial void OnIsForgotChanged(bool value) => RaiseForgot();
    partial void OnCodeSentChanged(bool value) => RaiseForgot();

    void RaiseForgot()
    {
        OnPropertyChanged(nameof(ShowAuthForm));
        OnPropertyChanged(nameof(ShowForgotStep1));
        OnPropertyChanged(nameof(ShowForgotStep2));
        OnPropertyChanged(nameof(ShowForgotLink));
        SocialError = "";
    }

    [RelayCommand]
    private void StartForgot()
    {
        IsForgot = true;
        CodeSent = false;
        SocialInfo = "";
    }

    [RelayCommand]
    private void CancelForgot()
    {
        IsForgot = false;
        CodeSent = false;
        SocialInfo = "";
    }

    [RelayCommand]
    private async Task SendResetCode()
    {
        var login = SocialName.Trim();
        if (login.Length == 0)
        {
            SocialError = Loc.T("social_enterLogin");
            return;
        }
        SocialBusy = true;
        SocialError = "";
        try
        {
            await Core.Social.SocialApi.ForgotPasswordAsync(login);
            CodeSent = true;
            SocialInfo = Loc.T("social_codeSent");
        }
        catch (Core.Social.SocialException e)
        {
            SocialError = e.Message;
        }
        finally
        {
            SocialBusy = false;
        }
    }

    [RelayCommand]
    private async Task ResetPassword()
    {
        if (ResetCode.Trim().Length != 6)
        {
            SocialError = Loc.T("social_err_bad_code");
            return;
        }
        if (SocialPassword.Length < 6)
        {
            SocialError = Loc.T("social_err_bad_password");
            return;
        }
        if (SocialPassword != SocialPassword2)
        {
            SocialError = Loc.T("social_passwordsDiffer");
            return;
        }
        SocialBusy = true;
        SocialError = "";
        try
        {
            var (token, username) = await Core.Social.SocialApi.ResetPasswordAsync(SocialName.Trim(), ResetCode.Trim(), SocialPassword);
            AddSocialAccount(username, token);
            IsForgot = false;
            CodeSent = false;
            ResetCode = "";
            SocialInfo = Loc.T("social_passwordChanged");
        }
        catch (Core.Social.SocialException e)
        {
            SocialError = e.Message;
        }
        finally
        {
            SocialBusy = false;
        }
    }

    void AddSocialAccount(string username, string token)
    {
        foreach (var old in Accounts.Where(a => a.Type == AccountType.Tealauncher && a.Name.Equals(username, StringComparison.OrdinalIgnoreCase)).ToList())
            Accounts.Remove(old);
        foreach (var clash in Accounts.Where(a => a.Type == AccountType.Offline && a.Name.Equals(username, StringComparison.OrdinalIgnoreCase)).ToList())
            Accounts.Remove(clash);
        var account = AccountStore.CreateTealauncher(username, token);
        Accounts.Add(account);
        Main.SelectedAccount = account;
        Main.SaveAccounts();
        Selected = account;
        SocialPassword = "";
        SocialPassword2 = "";
        OnPropertyChanged(nameof(DefaultText));
        LoggedIn?.Invoke(account.Name);
    }

    public bool IsLogin => !IsRegister;
    public string SocialButtonText => IsRegister ? Loc.T("social_register") : Loc.T("social_login");
    public string SocialSwitchText => IsRegister ? Loc.T("social_haveAccount") : Loc.T("social_noAccount");

    partial void OnIsRegisterChanged(bool value)
    {
        OnPropertyChanged(nameof(IsLogin));
        OnPropertyChanged(nameof(SocialButtonText));
        OnPropertyChanged(nameof(SocialSwitchText));
        OnPropertyChanged(nameof(ShowForgotLink));
        SocialError = "";
    }

    [RelayCommand] private void SwitchSocialMode() => IsRegister = !IsRegister;

    [RelayCommand]
    private async Task SocialSubmit()
    {
        var name = SocialName.Trim();
        SocialError = "";
        if (!AccountStore.IsValidOfflineName(name))
        {
            SocialError = Loc.T("accounts_invalidName");
            return;
        }
        if (SocialPassword.Length < 6)
        {
            SocialError = Loc.T("social_err_bad_password");
            return;
        }
        if (IsRegister && SocialPassword != SocialPassword2)
        {
            SocialError = Loc.T("social_passwordsDiffer");
            return;
        }
        SocialBusy = true;
        SocialInfo = "";
        try
        {
            if (IsRegister)
            {
                VerifyLogin = await Core.Social.SocialApi.RegisterAsync(name, SocialPassword, SocialEmail.Trim());
                NeedVerify = true;
                SocialInfo = Loc.T("social_verifySent", SocialEmail.Trim());
            }
            else
            {
                var (token, username) = await Core.Social.SocialApi.LoginAsync(name, SocialPassword);
                AddSocialAccount(username, token);
            }
        }
        catch (Core.Social.SocialException e) when (e.Code == "not_verified")
        {
            VerifyLogin = name;
            NeedVerify = true;
            SocialInfo = Loc.T("social_needVerify");
        }
        catch (Core.Social.SocialException e)
        {
            SocialError = e.Message;
        }
        finally
        {
            SocialBusy = false;
        }
    }

    public string DefaultText => Main.SelectedAccount == null ? "" : Loc.T("accounts_default", Main.SelectedAccount.Name);

    [RelayCommand]
    private async Task AddOffline()
    {
        var name = NewName.Trim();
        if (!AccountStore.IsValidOfflineName(name))
        {
            Error = Loc.T("accounts_invalidName");
            return;
        }
        if (Accounts.Any(a => a.Type == AccountType.Offline && string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            Error = Loc.T("accounts_exists");
            return;
        }
        if (await Core.Social.SocialApi.IsNameTakenAsync(name) == true)
        {
            Error = Loc.T("social_nickReserved", name);
            return;
        }
        var account = AccountStore.CreateOffline(name);
        Accounts.Add(account);
        Main.SelectedAccount = account;
        Main.SaveAccounts();
        Selected = account;
        NewName = "";
        Error = "";
        OnPropertyChanged(nameof(DefaultText));
        LoggedIn?.Invoke(account.Name);
    }

    [RelayCommand]
    private void Remove()
    {
        if (Selected == null) return;
        if (Selected is { Type: AccountType.Tealauncher, SocialToken: { } token })
            _ = Core.Social.SocialApi.LogoutAsync(token).ContinueWith(_ => { });
        Accounts.Remove(Selected);
        Main.SaveAccounts();
        Selected = Main.SelectedAccount;
        OnPropertyChanged(nameof(DefaultText));
    }

    [RelayCommand]
    private void SetDefault()
    {
        if (Selected == null) return;
        Main.SelectedAccount = Selected;
        Main.SaveAccounts();
        OnPropertyChanged(nameof(DefaultText));
    }
}
