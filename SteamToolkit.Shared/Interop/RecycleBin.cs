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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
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
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI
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
