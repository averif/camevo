using System.Globalization;
using System.Resources;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core;

/// <summary>Maps typed results to the short, localisable text users see (Resources/Messages.resx).</summary>
public static class UserMessages
{
    private static readonly ResourceManager Resources = new("WheelConvt.Core.Resources.Messages", typeof(UserMessages).Assembly);

    public static string For(ConversionErrorCode code) => Get($"Error_{code}");

    public static string For(ConversionNote note) => Get($"Note_{note}");

    public static string For(WheelMessage message) =>
        message == WheelMessage.None ? string.Empty : Get($"Wheel_{message}");

    public static string For(SkipReason reason) => Get($"Skip_{reason}");

    public static string For(ToolSkip skip) => Get($"ToolSkip_{skip}");

    /// <summary>Any resource text by key (tool names, preset labels, name suffixes).</summary>
    internal static string Text(string key) => Get(key);

    private static string Get(string key) =>
        Resources.GetString(key, CultureInfo.CurrentUICulture)
        ?? throw new InvalidOperationException($"Missing user message '{key}'.");
}
