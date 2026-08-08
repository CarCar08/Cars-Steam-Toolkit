using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using SteamToolkit.Models;

namespace SteamToolkit.Controls;

/// <summary>
/// Drives the activity log's <see cref="RichTextBox"/> from the log collection.
///
/// <para><b>Why a RichTextBox.</b> Through 2.5.0 the log was an <c>ItemsControl</c> of
/// <c>TextBlock</c>s, and WPF <c>TextBlock</c> cannot select text at all. You could copy the entire
/// log with a button, but not drag-select one line of it. A read-only <c>RichTextBox</c> is the only
/// WPF primitive that gives real cross-line selection while keeping per-entry colouring.</para>
///
/// <para><b>Why entries are appended, never rebuilt.</b> <c>ActivityLogService</c> retains 2000
/// entries and drains up to 400 per tick. Rebuilding the document on every change would rebuild
/// thousands of <c>Paragraph</c>s on the UI thread several times a second during a busy operation.
/// Appends are O(1); the full rebuild runs only on Reset, and builds a fresh document off-tree
/// before assigning it, which is far cheaper than mutating a live one.</para>
///
/// <para><b>Colour uses SetResourceReference, not a resolved brush.</b> A resolved brush would be
/// captured at append time and would not repaint when the theme is switched, leaving an old log
/// in the previous theme's colours.</para>
/// </summary>
public sealed class ActivityLogPresenter : IDisposable
{
    private readonly RichTextBox _host;
    private readonly INotifyCollectionChanged _source;
    private readonly IReadOnlyList<LogEntry> _entries;

    private bool _autoScroll = true;
    private bool _disposed;

    public ActivityLogPresenter(RichTextBox host, IReadOnlyList<LogEntry> entries)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _entries = entries ?? throw new ArgumentNullException(nameof(entries));
        _source = entries as INotifyCollectionChanged
                  ?? throw new ArgumentException("The log collection must raise change notifications.", nameof(entries));

        _host.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
        _source.CollectionChanged += OnCollectionChanged;

        Rebuild();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_disposed) return;

        if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems is not null)
        {
            foreach (var item in e.NewItems.OfType<LogEntry>())
            {
                _host.Document.Blocks.Add(CreateParagraph(item));
            }
        }
        else
        {
            // Reset covers the service's bulk trim past its retention cap, and Clear.
            Rebuild();
        }

        ScrollToEndIfFollowing();
    }

    /// <summary>Builds a fresh document off-tree, then swaps it in with a single assignment.</summary>
    private void Rebuild()
    {
        var document = NewDocument();

        foreach (var entry in _entries)
        {
            document.Blocks.Add(CreateParagraph(entry));
        }

        _host.Document = document;
    }

    private static FlowDocument NewDocument() => new()
    {
        // Without this the document lays out to a default page width and forces a horizontal
        // scrollbar instead of wrapping to the panel.
        PageWidth = double.NaN,
        PagePadding = new Thickness(0),
        LineHeight = double.NaN
    };

    private static Paragraph CreateParagraph(LogEntry entry)
    {
        var run = new Run(entry.DisplayText);

        // DynamicResource equivalent in code: repaints when the palette is swapped.
        run.SetResourceReference(TextElement.ForegroundProperty, BrushKeyFor(entry.Level));

        return new Paragraph(run)
        {
            Margin = new Thickness(0, 1, 0, 1)
        };
    }

    /// <summary>Mirrors <c>LogLevelToBrushConverter</c>, which the old TextBlock template used.</summary>
    private static string BrushKeyFor(LogLevel level) => level switch
    {
        LogLevel.Success => "SuccessBrush",
        LogLevel.Warning => "WarningBrush",
        LogLevel.Error => "DangerBrush",
        _ => "TextSecondaryBrush"
    };

    /// <summary>
    /// Keeps following the tail only while the user is already at the bottom. Forcing a scroll on
    /// every entry - which V1 did - makes reading back through the log during a long operation
    /// impossible.
    /// </summary>
    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeightChange != 0) return;

        _autoScroll = _host.VerticalOffset >= _host.ExtentHeight - _host.ViewportHeight - 2;
    }

    private void ScrollToEndIfFollowing()
    {
        if (!_autoScroll) return;

        // Queued at Background priority so layout has settled and the new extent is known.
        _host.Dispatcher.BeginInvoke(
            new Action(() => _host.ScrollToEnd()),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _source.CollectionChanged -= OnCollectionChanged;
        _host.RemoveHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
    }
}
