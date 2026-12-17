using Avalonia.Controls;
using Avalonia.Interactivity;
using Tealauncher.Core;

namespace Tealauncher.Views;

public partial class TermsWindow : Window
{
    readonly bool _requireAccept;

    public TermsWindow()
    {
        InitializeComponent();
    }

    public TermsWindow(bool requireAccept) : this()
    {
        _requireAccept = requireAccept;
        Services.OverlayHost.SetDismissible(this, !requireAccept);
        BodyText.Text = Terms.Text();
        AcceptButton.IsVisible = requireAccept;
        CloseText.Text = requireAccept ? Loc.T("update_exit") : Loc.T("update_close");
    }

    public bool Accepted { get; private set; }

    void OnAccept(object? sender, RoutedEventArgs e)
    {
        LauncherSettings.Current.AcceptedTermsVersion = Terms.Version;
        LauncherSettings.Save();
        Accepted = true;
        Close();
    }

    void OnClose(object? sender, RoutedEventArgs e) => Close();
}
