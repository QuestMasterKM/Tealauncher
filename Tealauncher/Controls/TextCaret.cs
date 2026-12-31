using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;

namespace Tealauncher.Controls;

public sealed class TextCaret : Control
{
    const double Spacing = 0.8;

    readonly TextBox _box;
    readonly TextPresenter _presenter;
    readonly DispatcherTimer _timer;
    bool _shown;

    TextCaret(TextBox box, TextPresenter presenter)
    {
        _box = box;
        _presenter = presenter;
        IsHitTestVisible = false;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) =>
        {
            _shown = !_shown;
            InvalidateVisual();
        };
    }

    public static void Register() =>
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<TextBox>((box, e) =>
        {
            if (e.NameScope.Find<TextPresenter>("PART_TextPresenter") is not { Parent: Panel panel } presenter) return;
            box.CaretBrush = Brushes.Transparent;
            box.LetterSpacing = Spacing;
            panel.Children.Add(new TextCaret(box, presenter));
        });

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _box.PropertyChanged += OnBoxChanged;
        _presenter.PropertyChanged += OnPresenterChanged;
        Restart();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _box.PropertyChanged -= OnBoxChanged;
        _presenter.PropertyChanged -= OnPresenterChanged;
        _timer.Stop();
    }

    void OnBoxChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsFocusedProperty) Restart();
    }

    void OnPresenterChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextPresenter.CaretIndexProperty || e.Property == TextPresenter.TextProperty || e.Property == BoundsProperty
            || e.Property == TextPresenter.SelectionStartProperty || e.Property == TextPresenter.SelectionEndProperty) Restart();
    }

    void Restart()
    {
        _timer.Stop();
        _shown = _box.IsFocused;
        if (_shown) _timer.Start();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (!_shown || _presenter.SelectionStart != _presenter.SelectionEnd) return;
        var place = _presenter.TextLayout.HitTestTextPosition(_presenter.CaretIndex);
        var text = _presenter.Text ?? "";
        var atEnd = _presenter.CaretIndex >= text.Length || text[_presenter.CaretIndex] is '\r' or '\n';
        var x = atEnd ? Math.Ceiling(place.X) : Math.Round(place.X - 0.5);
        x = place.X <= 0 ? 0 : Math.Clamp(x, 0, Math.Max(0, Bounds.Width - 1));
        var origin = _presenter.Bounds.Position;
        context.FillRectangle(_box.Foreground ?? Brushes.Gray, new Rect(origin.X + x, origin.Y + Math.Round(place.Y), 1, Math.Round(place.Height)));
    }
}
