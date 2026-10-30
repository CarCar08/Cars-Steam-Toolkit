using System.Runtime.InteropServices;

namespace SteamToolkit.Shared.Interop;

/// <summary>
/// Sends files and folders to the Recycle Bin via <c>SHFileOperation</c>.
/// <para>
/// Used instead of <c>Microsoft.VisualBasic.FileIO.FileSystem</c> so the app carries no
/// dependency beyond the Windows shell itself, and instead of <c>Directory.Delete</c> so a
/// wrong guess by the orphan detector is always recoverable by the user.
/// </para>
/// </summary>
public static class RecycleBin
{
    private const int FO_DELETE = 0x0003;

    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    /// <summary>
    /// Natural alignment, which is what shellapi.h uses on 64-bit Windows; it packs this struct to 1 byte only on 32-bit.
    /// Up to 2.6.0 it was declared with Pack = 1 in a 64-bit app, so Windows read pFrom and fFlags from the wrong offsets.
    /// The app ships as win-x64 only.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

    /// <summary>
    /// Moves a file or directory to the Recycle Bin.
    /// Returns false with a reason when the shell refuses or the operation is cancelled.
    /// </summary>
    public static bool TrySend(string path, out string? error)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            error = "No path was supplied.";
            return false;
        }

        // pFrom is a double-null-terminated list of null-separated paths.
        var operation = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = path + '\0' + '\0',
            // WANTNUKEWARNING: a folder too big for the Recycle Bin (game folders often are), or on a drive without one, would
            // otherwise be deleted for good while the log says it can be restored. With it, Windows asks first.
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING
        };

        var result = SHFileOperation(ref operation);

        if (result != 0)
        {
            error = $"The Windows shell reported error {result} while moving '{path}' to the Recycle Bin.";
            return false;
        }

        if (operation.fAnyOperationsAborted)
        {
            error = "The operation was cancelled.";
            return false;
        }

        error = null;
        return true;
    }
}
