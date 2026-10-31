using System.Globalization;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Core.Tools;

/// <summary>Why a value typed into a Custom dialog can't be used. Each maps to a short message.</summary>
public enum CustomInputError
{
    None,

    /// <summary>Percent: a whole number from 1 to 400.</summary>
    Percent,

    /// <summary>A side in pixels: a whole number from 1 to the largest side the app handles.</summary>
    Pixels,

    /// <summary>Fit: at least one of width and height.</summary>
    WidthOrHeight,

    /// <summary>Exact size: both width and height, and not too many pixels in total.</summary>
    WidthAndHeight,

    /// <summary>Compress target: a size from 10 KB to 1 GB.</summary>
    TargetSize,

    /// <summary>Compress target: not for files saved as PNG or TIFF (T9 decision D).</summary>
    TargetNotForLossless,
}

/// <summary>How the Resize dialog is set.</summary>
public enum ResizeChoice
{
    Percent,
    LongEdge,
    Box,
}

/// <summary>Size units for a Compress target.</summary>
public enum SizeUnit
{
    Kilobytes,
    Megabytes,
}

/// <summary>
/// Turns what was typed into the Custom dialogs (T9) into tool parameters, with the same limits the
/// worker checks again. Pure: the dialogs only show the error's message. Numbers are read in the
/// user's culture, and also in the invariant one, without thousands separators being misread as decimals.
/// </summary>
public static class CustomInput
{
    public static (ResizeParameters? Value, CustomInputError Error) Resize(ResizeChoice choice, string? percent, string? longEdge, string? width, string? height, bool keepAspect)
    {
        var maxSide = ConversionLimits.Default.MaxSide;
        switch (choice)
        {
            case ResizeChoice.Percent:
                return WholeNumber(percent, 1, ResizeParameters.MaxPercent) is { } p ? (ResizeParameters.Percent(p), CustomInputError.None) : (null, CustomInputError.Percent);
            case ResizeChoice.LongEdge:
                return WholeNumber(longEdge, 1, maxSide) is { } e ? (ResizeParameters.LongEdge(e), CustomInputError.None) : (null, CustomInputError.Pixels);
            case ResizeChoice.Box:
                var w = Blank(width) ? 0 : WholeNumber(width, 1, maxSide);
                var h = Blank(height) ? 0 : WholeNumber(height, 1, maxSide);
                if (w is null || h is null)
                {
                    return (null, CustomInputError.Pixels);
                }

                if (keepAspect)
                {
                    return w == 0 && h == 0 ? (null, CustomInputError.WidthOrHeight) : (ResizeParameters.Fit(w.Value, h.Value), CustomInputError.None);
                }

                var exact = ResizeParameters.Exact(w.Value, h.Value);
                return w == 0 || h == 0 || exact.Validate() != ToolParameterError.None ? (null, CustomInputError.WidthAndHeight) : (exact, CustomInputError.None);
            default:
                throw new ArgumentOutOfRangeException(nameof(choice));
        }
    }

    /// <summary>A level, or a target size when <paramref name="targetText"/> is used. A target is refused
    /// when any selected file would be saved as PNG or TIFF (<paramref name="formats"/>: the inputs).</summary>
    public static (CompressParameters? Value, CustomInputError Error) Compress(CompressLevel level, bool useTarget, string? targetText, SizeUnit unit, IEnumerable<ImageFormat> formats)
    {
        ArgumentNullException.ThrowIfNull(formats);
        if (!useTarget)
        {
            return Enum.IsDefined(level) ? (CompressParameters.Level(level), CustomInputError.None) : (null, CustomInputError.TargetSize);
        }

        if (!TargetAllowed(formats))
        {
            return (null, CustomInputError.TargetNotForLossless);
        }

        if (Number(targetText) is not { } value || value <= 0)
        {
            return (null, CustomInputError.TargetSize);
        }

        var bytes = unit == SizeUnit.Megabytes ? value * 1024 * 1024 : value * 1024;
        if (bytes < CompressParameters.MinTargetBytes || bytes > CompressParameters.MaxTargetBytes)
        {
            return (null, CustomInputError.TargetSize);
        }

        return (CompressParameters.TargetSize((long)Math.Round(bytes)), CustomInputError.None);
    }

    /// <summary>A target size only makes sense when no file is saved losslessly (PNG, TIFF).</summary>
    public static bool TargetAllowed(IEnumerable<ImageFormat> formats)
    {
        ArgumentNullException.ThrowIfNull(formats);
        return formats.All(f => ToolOutput.FormatFor(ToolOutputRule.SameFormat, f) is not (ImageFormat.Png or ImageFormat.Tiff));
    }

    /// <summary>The message for an error, from the resources (ready for translation).</summary>
    public static string Message(CustomInputError error) =>
        error == CustomInputError.None ? string.Empty : UserMessages.Text($"Custom_{error}");

    private static bool Blank(string? text) => string.IsNullOrWhiteSpace(text);

    private static int? WholeNumber(string? text, int min, int max)
    {
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t))
        {
            return null;
        }

        foreach (var culture in new[] { CultureInfo.CurrentCulture, CultureInfo.InvariantCulture })
        {
            if (int.TryParse(t, NumberStyles.Integer | NumberStyles.AllowThousands, culture, out var v))
            {
                return v >= min && v <= max ? v : null;
            }
        }

        return null;
    }

    private static double? Number(string? text)
    {
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t))
        {
            return null;
        }

        foreach (var culture in new[] { CultureInfo.CurrentCulture, CultureInfo.InvariantCulture })
        {
            if (double.TryParse(t, NumberStyles.Float, culture, out var v) && double.IsFinite(v))
            {
                return v;
            }
        }

        return null;
    }
}
