using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Tealauncher.ViewModels;

namespace Tealauncher.Controls;

public sealed class LogView : TextEditor
{
    public static readonly StyledProperty<ObservableCollection<LogLine>?> LinesProperty =
        AvaloniaProperty.Register<LogView, ObservableCollection<LogLine>?>(nameof(Lines));

    public static readonly StyledProperty<bool> AutoScrollProperty =
        AvaloniaProperty.Register<LogView, bool>(nameof(AutoScroll), true);

    readonly List<IBrush> _brushes = [];
    readonly List<LogLine> _added = [];
    int _removed;
    bool _reload;
    bool _scheduled;
    bool _attached;

    public LogView()
    {
        IsReadOnly = true;
        ShowLineNumbers = false;
        Background = Brushes.Transparent;
        FontFamily = new FontFamily("Cascadia Mono,Consolas,Menlo,monospace");
        FontSize = 12;
        Padding = new Thickness(8, 4);
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        Options.AllowScrollBelowDocument = false;
        Document = new TextDocument();
        Document.UndoStack.SizeLimit = 0;
        TextArea.TextView.LineTransformers.Add(new Colorizer(_brushes));
        ContextMenu = new ContextMenu
        {
            ItemsSource = new[]
            {
                Item("console_copySelected", Copy),
                Item("console_selectAll", SelectAll)
            }
        };
    }

    protected override Type StyleKeyOverride => typeof(TextEditor);

    public ObservableCollection<LogLine>? Lines
    {
        get => GetValue(LinesProperty);
        set => SetValue(LinesProperty, value);
    }

    public bool AutoScroll
    {
        get => GetValue(AutoScrollProperty);
        set => SetValue(AutoScrollProperty, value);
    }

    static MenuItem Item(string key, Action run)
    {
        var item = new MenuItem { Header = Loc.T(key) };
        item.Click += (_, _) => run();
        return item;
    }

    public bool FindNext(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || Document.TextLength == 0) return false;
        var from = Math.Min(SelectionStart + SelectionLength, Document.TextLength);
        var at = Document.IndexOf(text, from, Document.TextLength - from, StringComparison.OrdinalIgnoreCase);
        if (at < 0) at = Document.IndexOf(text, 0, Document.TextLength, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return false;
        Select(at, text.Length);
        var place = Document.GetLocation(at);
        ScrollTo(place.Line, place.Column);
        return true;
    }

    public void ScrollDown() => Dispatcher.UIThread.Post(ScrollToEnd, DispatcherPriority.Background);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != LinesProperty || !_attached) return;
        if (change.OldValue is ObservableCollection<LogLine> old) old.CollectionChanged -= OnLines;
        Hook();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Hook();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        if (Lines != null) Lines.CollectionChanged -= OnLines;
    }

    void Hook()
    {
        if (Lines != null)
        {
            Lines.CollectionChanged -= OnLines;
            Lines.CollectionChanged += OnLines;
        }
        _reload = true;
        Schedule();
    }

    void OnLines(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && e.NewStartingIndex == Lines!.Count - e.NewItems!.Count)
            _added.AddRange(e.NewItems.OfType<LogLine>());
        else if (e.Action == NotifyCollectionChangedAction.Remove && e.OldStartingIndex == 0)
            _removed += e.OldItems!.OfType<LogLine>().Sum(l => Rows(l).Length);
        else
            _reload = true;
        Schedule();
    }

    void Schedule()
    {
        if (_scheduled) return;
        _scheduled = true;
        Dispatcher.UIThread.Post(Flush, DispatcherPriority.Background);
    }

    static string[] Rows(LogLine line) => line.Text.ReplaceLineEndings("\n").Split('\n');

    void Flush()
    {
        _scheduled = false;
        if (_reload)
        {
            _reload = false;
            _removed = 0;
            _added.Clear();
            _added.AddRange(Lines ?? []);
            _brushes.Clear();
            Document.Text = "";
        }
        Append();
        Trim();
        if (AutoScroll && SelectionLength == 0) ScrollDown();
    }

    void Append()
    {
        if (_added.Count == 0) return;
        var rows = new List<string>();
        var first = _brushes.Count == 0;
        foreach (var line in _added)
        {
            foreach (var row in Rows(line))
            {
                rows.Add(row);
                _brushes.Add(line.Brush);
            }
        }
        _added.Clear();
        Document.Insert(Document.TextLength, (first ? "" : "\n") + string.Join('\n', rows));
    }

    void Trim()
    {
        var count = Math.Min(_removed, _brushes.Count);
        _removed = 0;
        if (count == 0) return;
        _brushes.RemoveRange(0, count);
        Document.Remove(0, _brushes.Count == 0 ? Document.TextLength : Document.GetLineByNumber(count + 1).Offset);
    }

    sealed class Colorizer(List<IBrush> brushes) : DocumentColorizingTransformer
    {
        protected override void ColorizeLine(DocumentLine line)
        {
            if (line.Length == 0 || line.LineNumber > brushes.Count) return;
            var brush = brushes[line.LineNumber - 1];
            ChangeLinePart(line.Offset, line.EndOffset, e => e.TextRunProperties.SetForegroundBrush(brush));
        }
    }
}
