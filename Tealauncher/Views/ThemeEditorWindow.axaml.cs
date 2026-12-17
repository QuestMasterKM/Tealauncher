using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Tealauncher.Views;

public partial class ThemeEditorWindow : Window
{
    public ThemeEditorWindow()
    {
        InitializeComponent();
    }

    void OnClose(object? sender, RoutedEventArgs e) => Close();
}
