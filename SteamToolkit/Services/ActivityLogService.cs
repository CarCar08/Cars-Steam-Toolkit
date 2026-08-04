using System.Collections.Concurrent;
using System.Text;
using System.Windows.Threading;
using SteamToolkit.Models;
using SteamToolkit.Shared.Collections;
using SteamToolkit.Shared.Diagnostics;

namespace SteamToolkit.Services;

/// <summary>
/// Collects activity-log entries from any thread and publishes them to the UI in batches.
/// <para>
/// V1 wrote each entry straight into the bound collection through a <b>blocking</b>
/// <c>Dispatcher.Invoke</c>. Cache cleaning logged once per file, so clearing a cache with
/// thousands of files meant thousands of blocking marshals, thousands of individual
/// collection-changed events and a queued scroll-to-bottom for every one - the UI froze solid,
/// and it was a deadlock hazard whenever the UI thread was waiting on a task that logged.
/// </para>
/// <para>
/// Here, producers only touch a lock-free queue. A single timer drains it on the UI thread at
/// a fixed cadence, so cost is bounded by the tick rate rather than by how much is logged.
/// </para>
/// </summary>
public sealed class ActivityLogService : IDisposable
{
    /// <summary>How often queued entries are published to the UI.</summary>
    private static readonly TimeSpan DrainInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>Entries retained in the UI. Older ones are dropped oldest-first.</summary>
    private const int MaxRetainedEntries = 2000;

    /// <summary>Ceiling on one drain, so a huge burst cannot stall the UI thread in a single tick.</summary>
    private const int MaxEntriesPerDrain = 400;

    private readonly ConcurrentQueue<LogEntry> _incoming = new();
    private readonly DispatcherTimer _drainTimer;
    private readonly Dispatcher _dispatcher;

    private long _droppedSinceLastDrain;
    private bool _disposed;

    public ActivityLogService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

        _drainTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = DrainInterval
        };
        _drainTimer.Tick += (_, _) => Drain();
        _drainTimer.Start();
    }

    /// <summary>The bound collection. Only ever mutated on the UI thread, inside <see cref="Drain"/>.</summary>
    public BulkObservableCollection<LogEntry> Entries { get; } = new();

    /// <summary>
    /// Raised on the UI thread for each entry at Success/Warning/Error level, so the tray
    /// service can surface a notification without every call site wiring one up.
    /// </summary>
    public event Action<LogEntry>? NotableEntryLogged;

    /// <summary>When true, per-file detail is recorded. Bound to the user's verbosity setting.</summary>
    public bool VerboseEnabled { get; set; }

    public void Info(string message) => Log(message, LogLevel.Info);

    public void Success(string message) => Log(message, LogLevel.Success);

    public void Warning(string message) => Log(message, LogLevel.Warning);

    public void Error(string message) => Log(message, LogLevel.Error);

    /// <summary>Records only when verbose logging is on - used for per-file cleanup detail.</summary>
    public void Detail(string message)
    {
        if (VerboseEnabled) Log(message, LogLevel.Info);
    }

    /// <summary>Logs an operation's real outcome. This is how a failure stops being reported as success.</summary>
    public void Result(OpResult result)
    {
        if (!result.Ok)
        {
            Error(result.Message);
        }
        else if (result.IsNoOp)
        {
            Info(result.Message);
        }
        else
        {
            Success(result.Message);
        }
    }

    public void Log(string message, LogLevel level)
    {
        if (_disposed || string.IsNullOrEmpty(message)) return;

        _incoming.Enqueue(new LogEntry(DateTime.Now, message, level));
    }

    /// <summary>Publishes queued entries immediately rather than waiting for the next tick.</summary>
    public void FlushNow()
    {
        if (_dispatcher.CheckAccess())
        {
            Drain();
        }
        else
        {
            _dispatcher.Invoke(Drain);
        }
    }

    private void Drain()
    {
        if (_incoming.IsEmpty) return;

        var batch = new List<LogEntry>();
        while (batch.Count < MaxEntriesPerDrain && _incoming.TryDequeue(out var entry))
        {
            batch.Add(entry);
        }

        if (batch.Count == 0) return;

        foreach (var entry in batch)
        {
            Entries.Add(entry);
        }

        TrimToCapacity();

        // Notifications fire after the collection settles so a handler can safely read Entries.
        foreach (var entry in batch)
        {
            if (entry.Level is LogLevel.Success or LogLevel.Warning or LogLevel.Error)
            {
                NotableEntryLogged?.Invoke(entry);
            }
        }
    }

    /// <summary>
    /// Drops the oldest entries in one bulk operation. V1 removed them one at a time with
    /// <c>RemoveAt(0)</c>, which is an O(n) shift plus a collection-changed event per removal.
    /// </summary>
    private void TrimToCapacity()
    {
        if (Entries.Count <= MaxRetainedEntries) return;

        var excess = Entries.Count - MaxRetainedEntries;
        _droppedSinceLastDrain += excess;

        Entries.ReplaceAll(Entries.Skip(excess).ToList());
    }

    /// <summary>Total entries discarded to stay within the retention cap.</summary>
    public long DroppedEntryCount => Interlocked.Read(ref _droppedSinceLastDrain);

    /// <summary>Renders the retained log as plain text for Copy and Export.</summary>
    public string ToPlainText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{AppPaths.ProductName} - activity log");
        sb.AppendLine($"Exported {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine(new string('-', 60));

        foreach (var entry in Entries.ToList())
        {
            var level = entry.Level == LogLevel.Info ? string.Empty : $"[{entry.Level.ToString().ToUpperInvariant()}] ";
            sb.AppendLine($"[{entry.Timestamp:HH:mm:ss}] {level}{entry.Message}");
        }

        return sb.ToString();
    }

    public void Clear()
    {
        _incoming.Clear();
        if (_dispatcher.CheckAccess())
        {
            Entries.Clear();
        }
        else
        {
            _dispatcher.Invoke(Entries.Clear);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _drainTimer.Stop();
        FlushNow();
    }
}
