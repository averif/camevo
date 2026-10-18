using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WheelConvt.Core.Conversion;

namespace WheelConvt.Native.Files;

public interface ISafeOutputFile : IDisposable
{
    /// <summary>Write the converted bytes here.</summary>
    Stream Stream { get; }

    /// <summary>Flushes, then claims the first free name from <paramref name="candidates"/> atomically
    /// (rename without replace) and returns it. Throws <see cref="ConversionException"/> with
    /// <see cref="ConversionErrorCode.CannotWriteOutput"/> if no name can be claimed.</summary>
    string Commit(IEnumerable<string> candidates);
}

public interface IOutputFileFactory
{
    /// <summary>Creates a hidden temp file in <paramref name="directory"/> that Windows deletes
    /// automatically if we crash or are killed before <see cref="ISafeOutputFile.Commit"/>.</summary>
    ISafeOutputFile Create(string directory);
}

public sealed class SafeOutputFileFactory : IOutputFileFactory
{
    public ISafeOutputFile Create(string directory) => SafeOutputFile.Create(directory);
}

/// <summary>
/// Temp file in the target folder (same volume, so the final rename is atomic), opened with DELETE
/// access and immediately marked delete-pending via <c>FileDispositionInfo</c>. If the process dies at
/// any point before commit, the OS deletes the file when the handle closes, so no partial output can be
/// left behind. Commit clears the pending delete and renames through the same handle without replacing
/// an existing file.
/// </summary>
internal sealed unsafe partial class SafeOutputFile : ISafeOutputFile
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint DELETE = 0x00010000;
    private const uint CREATE_NEW = 1;
    private const uint FILE_ATTRIBUTE_HIDDEN = 0x2;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    private const int FileBasicInfo = 0;
    private const int FileRenameInfo = 3;
    private const int FileDispositionInfo = 4;
    private const int ERROR_FILE_EXISTS = 80;
    private const int ERROR_ALREADY_EXISTS = 183;

    private readonly SafeFileHandle _handle;
    private readonly FileStream _stream;
    private bool _committed;

    private SafeOutputFile(SafeFileHandle handle)
    {
        _handle = handle;
        _stream = new FileStream(handle, FileAccess.ReadWrite, 64 * 1024, isAsync: false);
    }

    public Stream Stream => _stream;

    public static SafeOutputFile Create(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        var temp = Path.Combine(Path.GetFullPath(directory), $".wcvt-{Guid.NewGuid():N}.tmp");
        var handle = CreateFileW(temp, GENERIC_READ | GENERIC_WRITE | DELETE, 0, 0, CREATE_NEW, FILE_ATTRIBUTE_HIDDEN, 0);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new ConversionException(ConversionErrorCode.CannotWriteOutput, new Win32Exception(error));
        }

        if (!SetDisposition(handle, delete: true))
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            TryDeleteAfterFailedSetup(temp);
            throw new ConversionException(ConversionErrorCode.CannotWriteOutput, new Win32Exception(error));
        }

        return new SafeOutputFile(handle);
    }

    public string Commit(IEnumerable<string> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ObjectDisposedException.ThrowIf(_handle.IsClosed, this);
        if (_committed)
        {
            throw new InvalidOperationException("Already committed.");
        }

        _stream.Flush(flushToDisk: true);
        if (!SetDisposition(_handle, delete: false))
        {
            throw Failure();
        }

        foreach (var candidate in candidates)
        {
            if (TryRename(candidate, out var error))
            {
                _committed = true;
                ClearHiddenAttribute();
                _stream.Dispose();
                return candidate;
            }

            if (error is not (ERROR_ALREADY_EXISTS or ERROR_FILE_EXISTS))
            {
                RestoreDeletePending();
                throw new ConversionException(ConversionErrorCode.CannotWriteOutput, new Win32Exception(error));
            }
        }

        RestoreDeletePending();
        throw new ConversionException(ConversionErrorCode.CannotWriteOutput);
    }

    /// <summary>Closes the handle. If not committed, the temp file is deleted by the OS.</summary>
    public void Dispose() => _stream.Dispose();

    private static bool SetDisposition(SafeFileHandle handle, bool delete)
    {
        byte value = delete ? (byte)1 : (byte)0;
        return SetFileInformationByHandle(handle, FileDispositionInfo, &value, 1);
    }

    private static void TryDeleteAfterFailedSetup(string temp)
    {
        try
        {
            File.Delete(temp);
        }
        catch (IOException)
        {
            // Setup already failed and is being reported; the hidden temp file may remain.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above.
        }
    }

    private ConversionException Failure() =>
        new(ConversionErrorCode.CannotWriteOutput, new Win32Exception(Marshal.GetLastPInvokeError()));

    private void RestoreDeletePending()
    {
        // Best effort: if this fails the file stays hidden with a .tmp name; the error that brought
        // us here is what gets reported.
        _ = SetDisposition(_handle, delete: true);
    }

    private bool TryRename(string target, out int error)
    {
        // FILE_RENAME_INFO: { union { BOOLEAN ReplaceIfExists; DWORD Flags; }; HANDLE RootDirectory;
        // DWORD FileNameLength (bytes); WCHAR FileName[]; }
        var nameBytes = target.Length * sizeof(char);
        var offsetName = Marshal.OffsetOf<FILE_RENAME_INFO>(nameof(FILE_RENAME_INFO.FileName)).ToInt32();
        var size = offsetName + nameBytes + sizeof(char);
        var buffer = new byte[Math.Max(size, sizeof(FILE_RENAME_INFO))];
        fixed (byte* p = buffer)
        {
            var info = (FILE_RENAME_INFO*)p;
            info->Flags = 0; // ReplaceIfExists = FALSE
            info->RootDirectory = 0;
            info->FileNameLength = (uint)nameBytes;
            fixed (char* src = target)
            {
                Buffer.MemoryCopy(src, p + offsetName, nameBytes, nameBytes);
            }

            if (SetFileInformationByHandle(_handle, FileRenameInfo, p, (uint)size))
            {
                error = 0;
                return true;
            }
        }

        error = Marshal.GetLastPInvokeError();
        return false;
    }

    private void ClearHiddenAttribute()
    {
        // FILE_BASIC_INFO: zero times mean "leave unchanged".
        var info = new FILE_BASIC_INFO { FileAttributes = FILE_ATTRIBUTE_NORMAL };
        if (!SetFileInformationByHandle(_handle, FileBasicInfo, &info, (uint)sizeof(FILE_BASIC_INFO)))
        {
            // The output is complete and correctly named; only its hidden flag remains. Report it.
            throw new ConversionException(ConversionErrorCode.CannotWriteOutput, new Win32Exception(Marshal.GetLastPInvokeError()));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_RENAME_INFO
    {
        public uint Flags;
        public nint RootDirectory;
        public uint FileNameLength;
        public char FileName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_BASIC_INFO
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileInformationByHandle(SafeFileHandle hFile, int fileInformationClass, void* lpFileInformation, uint dwBufferSize);
}
