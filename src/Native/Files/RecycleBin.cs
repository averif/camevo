using System.Runtime.InteropServices;
using WheelConvt.Core.Pipeline;

namespace WheelConvt.Native.Files;

/// <summary>
/// Recycle Bin via SHFileOperationW(FO_DELETE, FOF_ALLOWUNDO). With FOF_ALLOWUNDO a drive that has no
/// Recycle Bin gets a *permanent* delete, so <see cref="IsAvailableFor"/> is conservative: only fixed
/// local drives where Windows confirms a Recycle Bin. Anything else is left in place by Undo.
/// </summary>
public sealed unsafe partial class RecycleBin : IRecycleBin
{
    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    public bool IsAvailableFor(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false; // UNC / network
        }

        var root = Path.GetPathRoot(full);
        if (root is null || new DriveInfo(root).DriveType != DriveType.Fixed)
        {
            return false;
        }

        var info = new SHQUERYRBINFO { cbSize = (uint)sizeof(SHQUERYRBINFO) };
        return SHQueryRecycleBinW(root, ref info) == 0;
    }

    public bool TryRecycle(string path)
    {
        var full = Path.GetFullPath(path);
        if (!IsAvailableFor(full) || !File.Exists(full))
        {
            return false;
        }

        var from = full + "\0\0"; // double-NUL terminated list of one file
        fixed (char* pFrom = from)
        {
            var op = new SHFILEOPSTRUCTW
            {
                wFunc = FO_DELETE,
                pFrom = (nint)pFrom,
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
            };
            var rc = SHFileOperationW(ref op);
            return rc == 0 && op.fAnyOperationsAborted == 0 && !File.Exists(full);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SHFILEOPSTRUCTW
    {
        public nint hwnd;
        public uint wFunc;
        public nint pFrom;
        public nint pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public nint hNameMappings;
        public nint lpszProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public uint cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [LibraryImport("shell32.dll")]
    internal static partial int SHFileOperationW(ref SHFILEOPSTRUCTW lpFileOp);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHQueryRecycleBinW(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);
}
