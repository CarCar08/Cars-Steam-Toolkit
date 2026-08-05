using System.IO;
using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Shared.Vdf;

namespace SteamToolkit.Steam;

/// <summary>
/// Reads and writes per-game launch options in <c>localconfig.vdf</c>.
///
/// <para><b>This is the highest-risk feature in the app, and it is written defensively.</b>
/// <c>localconfig.vdf</c> is typically 1-5 MB of per-game settings, controller bindings and
/// download state that this app deliberately does not model. Three rules follow from that:</para>
///
/// <list type="number">
/// <item><b>Steam must be closed.</b> Steam holds this file in memory and rewrites it wholesale
/// on exit, so an edit made while it runs is silently discarded - the user would see "Saved"
/// and nothing would change.</item>
/// <item><b>Edits are byte-range splices, never a parse-and-rewrite.</b> Re-serialising a file
/// we only partially understand risks mangling constructs the parser handles imperfectly. A
/// splice physically cannot alter a byte outside the range being replaced.</item>
/// <item><b>Every write is verified and rolled back on mismatch.</b> The file is reparsed after
/// writing and the change confirmed before the original is replaced.</item>
/// </list>
/// </summary>
public sealed class GameLaunchOptionsService
{
    private static readonly string[] AppsPath =
        ["UserLocalConfigStore", "Software", "Valve", "Steam", "apps"];

    private readonly ISteamPathProvider _paths;
    private readonly SteamSessionService _session;

    public GameLaunchOptionsService(ISteamPathProvider paths, SteamSessionService session)
    {
        _paths = paths;
        _session = session;
    }

    /// <summary>Path to a user's local config, or null when it does not exist.</summary>
    public string? GetLocalConfigPath(uint accountId)
    {
        var userData = _paths.Current.UserDataDir;
        if (userData is null) return null;

        var path = Path.Combine(userData, accountId.ToString(System.Globalization.CultureInfo.InvariantCulture), "config", "localconfig.vdf");
        return File.Exists(path) ? path : null;
    }

    /// <summary>Current launch options for one game, or empty when none are set.</summary>
    public Task<OpResult<string>> GetAsync(uint accountId, string appId) => Task.Run(() =>
    {
        var path = GetLocalConfigPath(accountId);
        if (path is null) return OpResult<string>.Failure("This account has no local Steam configuration on this computer.");

        var document = VdfParser.TryParseFile(path, out var error);
        if (document is null) return OpResult<string>.FromException(new InvalidDataException(error), "Could not read Steam's per-user configuration");

        var node = document.Find([.. AppsPath, appId, "LaunchOptions"]);
        return OpResult<string>.Success(node?.Value ?? string.Empty, "Read launch options.");
    });

    /// <summary>Every game with launch options set, keyed by app id.</summary>
    public Task<IReadOnlyDictionary<string, string>> GetAllAsync(uint accountId) =>
        Task.Run<IReadOnlyDictionary<string, string>>(() =>
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var path = GetLocalConfigPath(accountId);
            if (path is null) return result;

            var document = VdfParser.TryParseFile(path, out _);
            var apps = document?.Find(AppsPath);
            if (apps is null) return result;

            foreach (var app in apps.Children)
            {
                if (app.IsLeaf) continue;

                var options = app.GetString("LaunchOptions");
                if (!string.IsNullOrWhiteSpace(options)) result[app.Key] = options;
            }

            return result;
        });

    /// <summary>
    /// Sets launch options for one game. Refuses while Steam is running, splices the value in
    /// place, verifies the result reparses with the expected value, and only then swaps the
    /// file in.
    /// </summary>
    public async Task<OpResult> SetAsync(uint accountId, string appId, string gameName, string launchOptions)
    {
        if (_session.GetStatus().IsRunning)
        {
            return OpResult.Failure(
                "Close Steam before changing launch options - Steam rewrites this file when it exits and would discard the change.");
        }

        var path = GetLocalConfigPath(accountId);
        if (path is null) return OpResult.Failure("This account has no local Steam configuration on this computer.");

        return await Task.Run(() => Splice(path, appId, gameName, launchOptions)).ConfigureAwait(false);
    }

    private static OpResult Splice(string path, string appId, string gameName, string launchOptions)
    {
        try
        {
            var document = VdfParser.ParseFile(path);

            var appsNode = document.Find(AppsPath);
            if (appsNode is null)
            {
                return OpResult.Failure("Steam's per-user configuration does not have the expected structure; no change was made.");
            }

            if (appsNode.Get(appId) is null)
            {
                return OpResult.Failure(
                    $"Steam has no settings recorded for '{gameName}' yet. Launch the game once from Steam, then try again.");
            }

            var setResult = VdfWriter.SetValue(document, [.. AppsPath, appId, "LaunchOptions"], launchOptions.Trim());
            if (!setResult.Ok) return setResult.AsUntyped();

            var updated = setResult.Value!;
            var originalNodeCount = CountNodes(document);

            // Write to a temporary file and verify before replacing anything.
            var temp = path + ".tmp";
            File.WriteAllText(temp, updated);

            var reparsed = VdfParser.TryParseFile(temp, out var parseError);
            if (reparsed is null)
            {
                TryDelete(temp);
                return OpResult.Failure($"Refusing to save: the updated file did not parse ({parseError}). Your configuration is unchanged.");
            }

            if (CountNodes(reparsed) != originalNodeCount + (document.Find([.. AppsPath, appId, "LaunchOptions"]) is null ? 1 : 0))
            {
                TryDelete(temp);
                return OpResult.Failure("Refusing to save: the updated file did not match the expected structure. Your configuration is unchanged.");
            }

            var written = reparsed.Find([.. AppsPath, appId, "LaunchOptions"])?.Value;
            if (!string.Equals(written, launchOptions.Trim(), StringComparison.Ordinal))
            {
                TryDelete(temp);
                return OpResult.Failure("Refusing to save: the value did not read back correctly. Your configuration is unchanged.");
            }

            File.Replace(temp, path, destinationBackupFileName: null, ignoreMetadataErrors: true);

            return OpResult.Success(string.IsNullOrWhiteSpace(launchOptions)
                ? $"Cleared launch options for '{gameName}'."
                : $"Set launch options for '{gameName}' to '{launchOptions.Trim()}'.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VdfParseException)
        {
            return OpResult.FromException(ex, $"Could not update launch options for '{gameName}'");
        }
    }

    private static int CountNodes(VdfDocument document)
    {
        var count = 0;

        void Walk(VdfNode node)
        {
            count++;
            foreach (var child in node.Children) Walk(child);
        }

        foreach (var root in document.Roots) Walk(root);
        return count;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }
}
