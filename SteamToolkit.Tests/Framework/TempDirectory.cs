using System.IO;

namespace SteamToolkit.Tests.Framework;

/// <summary>
/// A scratch directory that deletes itself on dispose. Every destructive test in the suite
/// operates inside one of these - nothing in the test suite is permitted to write outside
/// its own temp tree, which is what keeps the destructive paths safe to exercise.
/// </summary>
public sealed class TempDirectory : IDisposable
{
    public string Path { get; }

    public TempDirectory(string label = "test")
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "CarsSteamToolkit.Tests");
        Path = System.IO.Path.Combine(root, $"{label}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path);
    }

    /// <summary>Creates (or overwrites) a file at a path relative to this directory, creating parents.</summary>
    public string WriteFile(string relativePath, string contents)
    {
        var full = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, contents);
        return full;
    }

    /// <summary>Creates a file of exactly <paramref name="bytes"/> length - used to assert exact cache-size math.</summary>
    public string WriteBytes(string relativePath, int bytes)
    {
        var full = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, new byte[bytes]);
        return full;
    }

    public string CreateDir(string relativePath)
    {
        var full = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(full);
        return full;
    }

    public string Combine(string relativePath) => System.IO.Path.Combine(Path, relativePath);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                // Clear read-only attributes that some tests deliberately set.
                foreach (var file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
                }

                Directory.Delete(Path, recursive: true);
            }
        }
        catch
        {
            // A leaked temp directory is not worth failing a test over; the OS reclaims it.
        }
    }
}
