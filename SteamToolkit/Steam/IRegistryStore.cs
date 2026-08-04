using Microsoft.Win32;

namespace SteamToolkit.Steam;

/// <summary>
/// Minimal registry surface, abstracted so registry-touching features - notably the account
/// switcher, which writes <c>HKCU\Software\Valve\Steam\AutoLoginUser</c> - can be tested
/// end-to-end against an in-memory store instead of the machine's real registry.
/// </summary>
public interface IRegistryStore
{
    string? ReadString(RegistryHive hive, string subKey, string valueName);

    bool WriteString(RegistryHive hive, string subKey, string valueName, string value);

    bool KeyExists(RegistryHive hive, string subKey);
}

/// <summary>Reads and writes the real Windows registry.</summary>
public sealed class WindowsRegistryStore : IRegistryStore
{
    public string? ReadString(RegistryHive hive, string subKey, string valueName)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var key = baseKey.OpenSubKey(subKey);
            return key?.GetValue(valueName) as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return null;
        }
    }

    public bool WriteString(RegistryHive hive, string subKey, string valueName, string value)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var key = baseKey.CreateSubKey(subKey, writable: true);
            if (key is null) return false;

            key.SetValue(valueName, value, RegistryValueKind.String);
            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return false;
        }
    }

    public bool KeyExists(RegistryHive hive, string subKey)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
            using var key = baseKey.OpenSubKey(subKey);
            return key is not null;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return false;
        }
    }
}

/// <summary>Test double. Never touches the machine.</summary>
public sealed class InMemoryRegistryStore : IRegistryStore
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> Values => _values;

    public string? ReadString(RegistryHive hive, string subKey, string valueName) =>
        _values.TryGetValue(Key(hive, subKey, valueName), out var value) ? value : null;

    public bool WriteString(RegistryHive hive, string subKey, string valueName, string value)
    {
        _values[Key(hive, subKey, valueName)] = value;
        return true;
    }

    public bool KeyExists(RegistryHive hive, string subKey) =>
        _values.Keys.Any(k => k.StartsWith($"{hive}|{subKey}|", StringComparison.OrdinalIgnoreCase));

    private static string Key(RegistryHive hive, string subKey, string valueName) => $"{hive}|{subKey}|{valueName}";
}
