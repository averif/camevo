using WheelConvt.Core.Conversion;

namespace WheelConvt.Core.Output;

/// <summary>The only way the app opens a user's original file: read-only, sharing read only, so
/// nothing we do can modify it and nobody can write it while we read.</summary>
public static class SourceFile
{
    public static FileStream OpenRead(string path)
    {
        try
        {
            return new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.Read,
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
                BufferSize = 64 * 1024,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new ConversionException(ConversionErrorCode.SourceUnreadable, ex);
        }
    }
}
