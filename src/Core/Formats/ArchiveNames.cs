using System.Text;
using WheelConvt.Core.Conversion;

namespace WheelConvt.Core.Formats;

public static class ArchiveNames
{
    public static string Validate(string? name)
    {
        if (string.IsNullOrEmpty(name) || Encoding.UTF8.GetByteCount(name) > 1024)
        {
            throw new ConversionException(ConversionErrorCode.UnsafeArchive);
        }

        var path = name.Replace('\\', '/');
        foreach (var part in path.Split('/'))
        {
            var stem = part.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (part.Length is 0 or > 240 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.Any(c => char.IsControl(c) || "<>:\"|?*".Contains(c) || c is '\u202a' or '\u202e') ||
                stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
                (stem.Length == 4 && stem[..3] is "COM" or "LPT" && "0123456789¹²³".Contains(stem[3])))
            {
                throw new ConversionException(ConversionErrorCode.UnsafeArchive);
            }
        }

        return path;
    }
}
