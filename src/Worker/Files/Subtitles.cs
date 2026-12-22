using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Worker;

internal static class Subtitles
{
    private const string Time = @"(?:[0-9]{1,4}:)?[0-5][0-9]:[0-5][0-9][.,][0-9]{3}";
    private static readonly Regex Timing = new($@"^({Time})[ \t]+-->[ \t]+({Time})([ \t].*)?$",
        RegexOptions.Multiline | RegexOptions.NonBacktracking);

    internal static bool HasTiming(string text) => Timing.IsMatch(text);

    private static long Millis(string stamp)
    {
        var fields = stamp.Split(':', ',', '.').Select(s => long.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        return (fields.Length == 4 ? fields[0] * 3600000 : 0) + fields[^3] * 60000 + fields[^2] * 1000 + fields[^1];
    }

    private static string Stamp(long ms, bool vtt) =>
        FormattableString.Invariant($"{ms / 3600000:00}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00}{(vtt ? '.' : ',')}{ms % 1000:000}");

    internal static byte[] Render(string text, DataJob job)
    {
        var vtt = job.To == DataFormat.Vtt;
        var output = new StringBuilder(vtt ? "WEBVTT\n\n" : "");
        var index = 0;
        foreach (var block in Regex.Split(text.Trim(), @"\n[ \t]*\n+"))
        {
            var lines = block.Trim().Split('\n');
            if (lines[0].StartsWith("WEBVTT", StringComparison.Ordinal) || lines[0].StartsWith("NOTE", StringComparison.Ordinal)
                || lines[0] is "REGION" or "STYLE")
            {
                continue;
            }

            var i = lines[0].Contains("-->", StringComparison.Ordinal) ? 0 : 1;
            if (i + 1 >= lines.Length || Timing.Match(lines[i]) is not { Success: true } match)
            {
                throw new ConversionException(ConversionErrorCode.Corrupt);
            }

            var start = Millis(match.Groups[1].Value) + job.ShiftMs;
            var end = Millis(match.Groups[2].Value) + job.ShiftMs;
            if (end <= start)
            {
                throw new ConversionException(ConversionErrorCode.Corrupt);
            }

            if (start < 0)
            {
                throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
            }

            var body = string.Join('\n', lines.Skip(i + 1));
            index++;
            if (job.To == DataFormat.Txt)
            {
                output.AppendLine(System.Net.WebUtility.HtmlDecode(Regex.Replace(body, "<[^>\\n]+>", "", RegexOptions.NonBacktracking)));
                continue;
            }

            if (!vtt)
            {
                output.Append(index).Append('\n');
            }
            else if (i == 1)
            {
                output.Append(lines[0]).Append('\n');
            }

            output.Append(Stamp(start, vtt)).Append(" --> ").Append(Stamp(end, vtt));
            if (vtt)
            {
                output.Append(match.Groups[3].Value);
            }

            output.Append('\n').Append(body).Append("\n\n");
        }

        if (index == 0)
        {
            throw new ConversionException(ConversionErrorCode.Corrupt);
        }

        return Encoding.UTF8.GetBytes(output.ToString());
    }
}
