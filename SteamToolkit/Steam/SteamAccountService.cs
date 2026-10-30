using System.Globalization;
using System.IO;
using Microsoft.Win32;
using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Shared.Vdf;

namespace SteamToolkit.Steam;

/// <summary>A Steam account this machine has signed into before.</summary>
public sealed record SteamAccount(
    string SteamId64,
    string AccountName,
    string PersonaName,
    bool RememberPassword,
    bool IsMostRecent,
    DateTime? LastLogin)
{
    /// <summary>32-bit account id, which is the folder name under <c>userdata</c>.</summary>
    public uint AccountId => SteamIdConverter.ToAccountId(SteamId64);

    public string DisplayName => string.IsNullOrWhiteSpace(PersonaName) ? AccountName : PersonaName;

    public string LastLoginDisplay => LastLogin is null ? "Unknown" : LastLogin.Value.ToString("d MMM yyyy, HH:mm");

    public string Initials
    {
        get
        {
            var source = DisplayName.Trim();
            if (source.Length == 0) return "?";

            var parts = source.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2
                ? $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}"
                : char.ToUpperInvariant(source[0]).ToString();
        }
    }
}

/// <summary>Converts between the 64-bit SteamID and the 32-bit account id used by userdata folders.</summary>
public static class SteamIdConverter
{
    private const long SteamIdBase = 76561197960265728L;

    public static uint ToAccountId(string steamId64) =>
        long.TryParse(steamId64, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > SteamIdBase
            ? (uint)(id - SteamIdBase)
            : 0;

    public static string ToSteamId64(uint accountId) =>
        (SteamIdBase + accountId).ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Lists the accounts saved on this machine and switches which one Steam signs in as.
/// <para>
/// <b>Scope, deliberately limited.</b> This never reads, stores or transmits passwords, and
/// never touches the <c>ssfn*</c> Steam Guard token files. It changes only which account name
/// Steam auto-fills, which is a preference, not a credential.
/// </para>
/// <para>
/// Switching therefore does <em>not</em> guarantee a signed-in session: Steam will still prompt
/// for a password or Steam Guard code if its saved session for that account has expired. The
/// success message says so rather than overstating what happened.
/// </para>
/// </summary>
public sealed class SteamAccountService
{
    private const string SteamRegistryKey = @"Software\Valve\Steam";

    private readonly ISteamPathProvider _paths;
    private readonly IRegistryStore _registry;
    private readonly SteamSessionService _session;

    public SteamAccountService(ISteamPathProvider paths, IRegistryStore registry, SteamSessionService session)
    {
        _paths = paths;
        _registry = registry;
        _session = session;
    }

    /// <summary>The account Steam currently signs in as, per the registry.</summary>
    public string? CurrentAutoLoginUser =>
        _registry.ReadString(RegistryHive.CurrentUser, SteamRegistryKey, "AutoLoginUser");

    public Task<IReadOnlyList<SteamAccount>> ListAsync() => Task.Run<IReadOnlyList<SteamAccount>>(() =>
    {
        var loginUsers = _paths.Current.LoginUsersFile;
        if (loginUsers is null || !File.Exists(loginUsers)) return Array.Empty<SteamAccount>();

        var document = VdfParser.TryParseFile(loginUsers, out _);
        var root = document?.Root;
        if (root is null) return Array.Empty<SteamAccount>();

        var accounts = new List<SteamAccount>();

        foreach (var user in root.Children)
        {
            if (user.IsLeaf) continue;

            var accountName = user.GetString("AccountName") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(accountName)) continue;

            accounts.Add(new SteamAccount(
                SteamId64: user.Key,
                AccountName: accountName,
                PersonaName: user.GetString("PersonaName") ?? accountName,
                RememberPassword: user.GetString("RememberPassword") == "1",
                IsMostRecent: user.GetString("MostRecent") == "1",
                LastLogin: FromUnixSeconds(user.GetInt64("Timestamp"))));
        }

        return accounts
            .OrderByDescending(a => a.IsMostRecent)
            .ThenByDescending(a => a.LastLogin ?? DateTime.MinValue)
            .ToList();
    });

    /// <summary>
    /// Points Steam at a different saved account. Steam must be closed first, because it
    /// rewrites both the registry value and <c>loginusers.vdf</c> as it exits and would
    /// overwrite the change.
    /// </summary>
    public async Task<OpResult> SwitchToAsync(SteamAccount account)
    {
        if (_session.GetStatus().IsRunning)
        {
            return OpResult.Failure("Close Steam before switching accounts - it rewrites its login settings when it exits, which would undo the change.");
        }

        var loginUsers = _paths.Current.LoginUsersFile;
        if (loginUsers is null || !File.Exists(loginUsers))
        {
            return OpResult.Failure("Steam's saved-account file was not found.");
        }

        // loginusers.vdf first, the registry second: if the file can't be written nothing has
        // changed yet, and if the registry write fails the file is put back. Either way the two
        // never disagree about who Steam signs in as.
        var vdfResult = await Task.Run(() => UpdateMostRecentFlag(loginUsers, account.SteamId64)).ConfigureAwait(false);
        if (!vdfResult.Ok) return vdfResult.AsUntyped();

        if (!_registry.WriteString(RegistryHive.CurrentUser, SteamRegistryKey, "AutoLoginUser", account.AccountName))
        {
            var original = vdfResult.Value ?? string.Empty;
            var undo = await Task.Run(() => WriteVerified(loginUsers, original)).ConfigureAwait(false);

            return OpResult.Failure(undo.Ok
                ? "Could not update Steam's auto-login setting in the registry, so nothing was changed."
                : $"Could not update Steam's auto-login setting in the registry, and putting back Steam's saved-account file failed too: {undo.Message}");
        }

        return OpResult.Success(
            $"Switched to {account.DisplayName}. Steam will ask for a password or Steam Guard code if its saved sign-in for this account has expired.");
    }

    /// <summary>
    /// Returns <paramref name="text"/> (a <c>loginusers.vdf</c>) with exactly one account
    /// carrying <c>MostRecent "1"</c>: the target. Values are spliced in place; the target gets the
    /// key added if its entry has none, which older or hand-edited files can lack.
    /// </summary>
    public static OpResult<string> SetMostRecentInText(string text, string targetSteamId64)
    {
        var document = VdfParser.Parse(text);
        var root = document.Root;
        if (root is null) return OpResult<string>.Failure("Steam's saved-account file could not be read.");

        var target = root.Get(targetSteamId64);
        if (target is null || target.IsLeaf)
        {
            return OpResult<string>.Failure("That account is no longer in Steam's saved-account file.");
        }

        var edits = new List<(SourceSpan Span, string Replacement)>();

        foreach (var user in root.Children)
        {
            if (user.IsLeaf) continue;

            var wanted = string.Equals(user.Key, targetSteamId64, StringComparison.Ordinal) ? "1" : "0";
            var flag = user.Get("MostRecent");

            if (flag is { IsLeaf: true } && flag.Value != wanted)
            {
                edits.Add((flag.ValueSpan, $"\"{wanted}\""));
            }
        }

        // Apply right-to-left so earlier spans stay valid as the text shifts.
        foreach (var (span, replacement) in edits.OrderByDescending(e => e.Span.Start))
        {
            text = string.Concat(text.AsSpan(0, span.Start), replacement, text.AsSpan(span.End));
        }

        if (target.Get("MostRecent") is null)
        {
            var added = VdfWriter.SetValue(VdfParser.Parse(text), [root.Key, target.Key, "MostRecent"], "1");
            if (!added.Ok) return added;
            text = added.Value!;
        }

        return OpResult<string>.Success(text, "Updated Steam's saved-account file.");
    }

    /// <summary>Rewrites <c>loginusers.vdf</c>, returning the original text so the caller can undo.</summary>
    private static OpResult<string> UpdateMostRecentFlag(string loginUsersPath, string targetSteamId64)
    {
        try
        {
            var original = File.ReadAllText(loginUsersPath);

            var updated = SetMostRecentInText(original, targetSteamId64);
            if (!updated.Ok) return updated;

            if (string.Equals(updated.Value, original, StringComparison.Ordinal))
            {
                return OpResult<string>.Success(original, "Steam's saved-account file already matched.");
            }

            var write = WriteVerified(loginUsersPath, updated.Value!);
            return write.Ok ? OpResult<string>.Success(original, write.Message) : OpResult<string>.Failure(write.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VdfParseException)
        {
            return OpResult<string>.FromException(ex, "Could not update Steam's saved-account file");
        }
    }

    /// <summary>Writes beside the file, confirms the result still parses, then swaps it in.</summary>
    private static OpResult WriteVerified(string loginUsersPath, string text)
    {
        try
        {
            var temp = loginUsersPath + ".tmp";
            File.WriteAllText(temp, text);

            if (VdfParser.TryParseFile(temp, out var error) is null)
            {
                File.Delete(temp);
                return OpResult.Failure($"Refusing to save: the updated file did not parse ({error}).");
            }

            File.Replace(temp, loginUsersPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            return OpResult.Success("Updated Steam's saved-account file.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OpResult.FromException(ex, "Could not update Steam's saved-account file");
        }
    }

    private static DateTime? FromUnixSeconds(long seconds)
    {
        if (seconds <= 0) return null;

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
