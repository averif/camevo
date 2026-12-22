using System.ComponentModel;
using System.Runtime.InteropServices;
using WheelConvt.Core.Conversion;

namespace WheelConvt.Native.Files;

internal static partial class OutputSpace
{
    internal static ConversionException Failure(int error) => Failure(new Win32Exception(error));

    internal static ConversionException Failure(Exception error)
    {
        var code = error is Win32Exception win ? win.NativeErrorCode : error.HResult & 0xffff;
        return new ConversionException(code is 39 or 112 ? ConversionErrorCode.DiskFull : ConversionErrorCode.CannotWriteOutput, error);
    }

    // Respect quotas and mounted volumes. If the query fails, rely on write errors.
    internal static long Available(string directory) =>
        GetDiskFreeSpaceExW(Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar, out var available, 0, 0) != 0
            ? (long)Math.Min(available, long.MaxValue) : long.MaxValue;

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetDiskFreeSpaceExW(string directory, out ulong available, nint total, nint free);
}
