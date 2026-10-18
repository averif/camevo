using System.Globalization;
using System.IO;

namespace Spike.App;

/// <summary>
/// Local text log for the spike results: timings, counts, clipboard format names.
/// Never write file names, paths, or contents here (CLAUDE.md rule 4).
/// </summary>
public static class SpikeLog
{
    private static readonly object s_gate = new();

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WheelConvtSpike", "spike.log");

    public static event EventHandler<string>? Written;

    public static void Write(string message)
    {
        var line = $"{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)}  {message}";
        lock (s_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
            catch (IOException)
            {
                // The on-screen log below still shows the line; a locked log file must not crash the spike.
                line += "  (not written to log file)";
            }
            catch (UnauthorizedAccessException)
            {
                line += "  (not written to log file)";
            }
        }

        Written?.Invoke(null, line);
    }

    /// <summary>Exception summary without the message (messages can contain paths).</summary>
    public static string Describe(Exception? ex) =>
        ex is null ? "unknown error" : $"{ex.GetType().FullName} 0x{ex.HResult:X8}{Environment.NewLine}{ex.StackTrace}";
}
