using System.Globalization;

namespace WheelConvt.App.Logging;

/// <summary>
/// Local log at %LOCALAPPDATA%\WheelConvt\logs. <see cref="Info"/> lines must never contain file
/// names, paths or file contents (CLAUDE.md rule 4): counts, timings and error codes only.
/// <see cref="Debug"/> lines (which may contain names) are written only when the user turned on debug
/// logging. Nothing is ever sent anywhere.
/// </summary>
internal sealed class AppLog
{
    private const long MaxBytes = 1024 * 1024;
    private readonly object _gate = new();

    public AppLog(string? directory = null)
    {
        Directory = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WheelConvt", "logs");
    }

    public string Directory { get; }

    public bool DebugEnabled { get; set; }

    public void Info(string message) => Write("INFO ", message);

    public void Error(string message) => Write("ERROR", message);

    public void Debug(string message)
    {
        if (DebugEnabled)
        {
            Write("DEBUG", message);
        }
    }

    /// <summary>Exception type and stack only: messages can contain paths.</summary>
    public static string Describe(Exception? ex) =>
        ex is null ? "unknown" : $"{ex.GetType().FullName} 0x{ex.HResult:X8}{Environment.NewLine}{ex.StackTrace}";

    private void Write(string level, string message)
    {
        var line = $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} {level} {message}{Environment.NewLine}";
        lock (_gate)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                var path = Path.Combine(Directory, "wheelconvt.log");
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                {
                    File.Move(path, path + ".1", overwrite: true);
                }

                File.AppendAllText(path, line);
            }
            catch (IOException)
            {
                // Logging must never break the app; the line is lost.
            }
            catch (UnauthorizedAccessException)
            {
                // Same as above.
            }
        }
    }
}
