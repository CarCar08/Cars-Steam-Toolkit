using System.IO;
using System.Text.Json;
using SteamToolkit.Shared.Diagnostics;

namespace SteamToolkit.Services;

/// <summary>Outcome of loading settings, including anything the user should be told about.</summary>
public sealed record SettingsLoadResult(AppSettings Settings, bool WasReset, bool Migrated, string? Warning);

/// <summary>
/// Reads and writes <c>settings.json</c>.
/// <para>
/// Three V1 defects are fixed here. Loading a corrupt file silently reset every setting to
/// default with no notice; a failed write silently did nothing, so a toggle would appear to
/// work and be gone next launch; and writes were not atomic, so a crash mid-write left a
/// truncated file that then silently reset everything on the next run.
/// </para>
/// </summary>
public sealed class SettingsService : IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,

        // Enums are stored by name so the file stays readable and reordering an enum can never
        // silently change a saved preference. Registered here rather than as an attribute on
        // each enum, so it also covers AppTheme, which lives in the shared library and should
        // not carry serialization concerns.
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    /// <summary>Coalesces the burst of writes produced by flipping several toggles in a row.</summary>
    private static readonly TimeSpan SaveDebounce = TimeSpan.FromMilliseconds(400);

    private readonly AppPaths _paths;
    private readonly object _gate = new();
    private readonly System.Threading.Timer _debounceTimer;

    private AppSettings? _pending;
    private bool _disposed;

    public SettingsService(AppPaths paths)
    {
        _paths = paths;
        _debounceTimer = new System.Threading.Timer(_ => FlushPending(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>Raised when a save fails, so the activity log can surface it instead of losing it.</summary>
    public event Action<OpResult>? SaveFailed;

    public string SettingsFilePath => _paths.SettingsFile;

    public SettingsLoadResult Load()
    {
        if (!File.Exists(_paths.SettingsFile))
        {
            return new SettingsLoadResult(new AppSettings(), WasReset: false, Migrated: false, Warning: null);
        }

        string json;
        try
        {
            json = File.ReadAllText(_paths.SettingsFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new SettingsLoadResult(new AppSettings(), WasReset: false, Migrated: false,
                Warning: $"Could not read settings ({ex.Message}). Using defaults for this session; your saved file was left untouched.");
        }

        AppSettings? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            var quarantine = Quarantine(json);
            return new SettingsLoadResult(new AppSettings(), WasReset: true, Migrated: false,
                Warning: $"Settings file was unreadable ({ex.Message}). It has been kept as '{quarantine}' and defaults restored.");
        }

        if (parsed is null)
        {
            var quarantine = Quarantine(json);
            return new SettingsLoadResult(new AppSettings(), WasReset: true, Migrated: false,
                Warning: $"Settings file was empty. It has been kept as '{quarantine}' and defaults restored.");
        }

        var migrated = Migrate(parsed);
        parsed.Sanitize();

        return new SettingsLoadResult(parsed, WasReset: false, migrated,
            migrated ? "Settings were upgraded from an earlier version." : null);
    }

    /// <summary>
    /// Queues a save. Repeated calls within the debounce window collapse into one write, so
    /// flipping several toggles does not mean several serialise-and-write cycles on the UI
    /// thread. Always paired with <see cref="Flush"/> at shutdown.
    /// </summary>
    public void RequestSave(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_gate)
        {
            if (_disposed) return;
            _pending = settings.Clone();
            _debounceTimer.Change(SaveDebounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Writes any queued save immediately. Safe to call when nothing is pending.</summary>
    public OpResult Flush()
    {
        AppSettings? pending;

        lock (_gate)
        {
            pending = _pending;
            _pending = null;
            _debounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        return pending is null ? OpResult.NoOp("No settings changes to write.") : Save(pending);
    }

    /// <summary>Writes settings synchronously and atomically.</summary>
    public OpResult Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        settings.Sanitize();
        settings.SchemaVersion = AppSettings.CurrentSchemaVersion;

        try
        {
            Directory.CreateDirectory(_paths.DataDirectory);

            var json = JsonSerializer.Serialize(settings, SerializerOptions);
            var temp = _paths.SettingsFile + ".tmp";

            File.WriteAllText(temp, json);

            // Write-temp-then-swap: an interrupted write can never leave a half-written
            // settings.json, only an orphaned .tmp that the next save overwrites.
            if (File.Exists(_paths.SettingsFile))
            {
                File.Replace(temp, _paths.SettingsFile, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temp, _paths.SettingsFile);
            }

            return OpResult.Success("Settings saved.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
        {
            var result = OpResult.FromException(ex, "Could not save settings");
            SaveFailed?.Invoke(result);
            return result;
        }
    }

    private void FlushPending()
    {
        try
        {
            Flush();
        }
        catch (Exception ex)
        {
            // The timer callback runs on a pool thread; an escape here would tear down the process.
            SaveFailed?.Invoke(OpResult.FromException(ex, "Could not save settings"));
        }
    }

    /// <summary>Applies forward migrations. Returns true when the file needed upgrading.</summary>
    private static bool Migrate(AppSettings settings)
    {
        if (settings.SchemaVersion >= AppSettings.CurrentSchemaVersion) return false;

        // Schema 0/1 (Steam Toolkit v1) -> 2. Every v1 property name is unchanged, so the
        // values already deserialised correctly and the new fields hold their defaults.
        // Nothing to translate.

        // Schema 2 -> 3: the activity log gained a third state (Hidden) and a remembered height,
        // replacing a single Expanded/Collapsed bool. Carry the old choice across rather than
        // resetting everyone to the default.
        if (settings.SchemaVersion < 3)
        {
            settings.LogPanelState = settings.LogPanelExpanded ? LogPanelState.Expanded : LogPanelState.Collapsed;
        }

        settings.SchemaVersion = AppSettings.CurrentSchemaVersion;
        return true;
    }

    /// <summary>Preserves an unreadable settings file instead of overwriting it, and returns its name.</summary>
    private string Quarantine(string originalJson)
    {
        var name = $"settings.corrupt.{DateTime.Now:yyyyMMdd_HHmmss}.json";

        try
        {
            Directory.CreateDirectory(_paths.DataDirectory);
            File.WriteAllText(Path.Combine(_paths.DataDirectory, name), originalJson);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return "(could not be saved)";
        }

        return name;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }

        Flush();
        _debounceTimer.Dispose();
    }
}
