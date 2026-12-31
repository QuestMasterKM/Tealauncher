using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tealauncher.ViewModels;

namespace Tealauncher.Views;

public partial class ChatView : UserControl
{
    SocialViewModel? _social;
    INotifyCollectionChanged? _messages;

    public ChatView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Connect((DataContext as CommunityViewModel)?.Social);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Connect(null);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (VisualRoot != null) Connect((DataContext as CommunityViewModel)?.Social);
    }

    void Connect(SocialViewModel? social)
    {
        if (_social != null) _social.PropertyChanged -= OnSocialChanged;
        _social = social;
        if (_social != null) _social.PropertyChanged += OnSocialChanged;
        HookMessages();
    }

    void OnSocialChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SocialViewModel.Messages)) HookMessages();
    }

    void HookMessages()
    {
        if (_messages != null) _messages.CollectionChanged -= OnMessages;
        _messages = _social?.Messages;
        if (_messages != null) _messages.CollectionChanged += OnMessages;
        ScrollDown();
    }

    void OnMessages(object? sender, NotifyCollectionChangedEventArgs e) => ScrollDown();

    void ScrollDown() => Dispatcher.UIThread.Post(() => Scroll.ScrollToEnd(), DispatcherPriority.Background);

    void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.ViewportDelta.Y == 0) return;
        var bottom = Scroll.Offset.Y - e.OffsetDelta.Y + Scroll.Viewport.Height - e.ViewportDelta.Y;
        if (bottom >= Scroll.Extent.Height - e.ExtentDelta.Y - 4) ScrollDown();
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _social?.SendChatCommand.Execute(null);
        else if (e.Key == Key.Escape && _social is { HasReplyTo: true })
        {
            _social.CancelReplyCommand.Execute(null);
            e.Handled = true;
        }
    }

    void OnReply(object? sender, RoutedEventArgs e) => Input.Focus();
}
