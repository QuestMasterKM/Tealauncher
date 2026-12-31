using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class FeedView : UserControl
{
    public FeedView()
    {
        InitializeComponent();
        PostBox.AddHandler(KeyDownEvent, OnPostKey, RoutingStrategies.Tunnel);
    }

    void OnPostKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers.HasFlag(KeyModifiers.Shift)) return;
        e.Handled = true;
        (DataContext as FeedViewModel)?.PublishCommand.Execute(null);
    }

    void OnCommentKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (sender as Control)?.DataContext is PostViewModel post) post.CommentCommand.Execute(null);
    }
}
