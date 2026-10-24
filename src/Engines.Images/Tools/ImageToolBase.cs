using ImageMagick;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;

namespace WheelConvt.Engines.Images.Tools;

/// <summary>
/// Shared path for the single-input tools (PHASE2_PLAN.md sections 3 and 5). It uses the Phase 1
/// engine's own steps, so tools get the same protection and rules as conversions: the decoder is
/// forced to the detected format, the header is checked before any pixels exist, cut-off files are
/// refused, pixels are made upright first (orientation records reset to 1), colour goes to sRGB,
/// location is removed by default. Multi-page TIFF keeps every page; other multi-frame inputs use
/// the first frame with a note. JPEGs are re-encoded at the source's own estimated quality (Q5).
/// </summary>
public abstract class ImageToolBase : IImageTool
{
    /// <summary>Total pixels across all pages of one job (input, and output for Resize). Per-page limits
    /// alone would let a 500-page TIFF of large pages keep the worker busy until it is killed.</summary>
    public const long MaxTotalPixels = 1_000_000_000;

    protected ImageToolBase(ImageToolId id) =>
        Declaration = ImageToolDeclarations.All.Single(d => d.Id == id);

    public ToolDeclaration Declaration { get; }

    public async Task<ConversionOutcome> RunAsync(ToolRequest request, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(progress);

        // Everything here may come from another process: check it all again (plan section 3).
        if (request.Parameters.Tool != Declaration.Id || request.Parameters.Validate() != ToolParameterError.None || request.Inputs.Count != 1)
        {
            throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
        }

        var input = request.Inputs[0];
        if (!Declaration.Inputs.Contains(input.Format))
        {
            throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        MagickSetup.EnsureInitialized();
        progress.Report(new ConversionProgress(ConversionStage.Reading, 0));
        var bytes = await ImageConverter.ReadAllAsync(input.Content, request.Options.Limits.MaxInputBytes, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            return Run(bytes, input.Format, request, progress, cancellationToken);
        }
        catch (ConversionException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ImageConverter.Map(ex) is { } code)
        {
            throw new ConversionException(code, ex);
        }
    }

    /// <summary>Called with the header sizes before any pixels are decoded (not for SVG). Set
    /// <paramref name="skip"/> to write nothing, throw <see cref="ConversionException"/> to refuse, set
    /// read hints on <paramref name="settings"/>, and return whatever <see cref="Transform"/> needs.</summary>
    private protected virtual object? Plan(IReadOnlyList<ImageConverter.HeaderFrame> frames, ImageFormat from, ToolParameters parameters, MagickReadSettings settings, ConversionLimits limits, out ToolSkip? skip)
    {
        skip = null;
        return null;
    }

    /// <summary>The SVG raster size for this job (vector input is rendered directly at the size needed).</summary>
    private protected virtual int SvgLongSide(ToolParameters parameters, ConversionOptions options) => options.SvgLongSide;

    /// <summary>The tool's own work on one upright, prepared frame. <paramref name="plan"/> is what
    /// <see cref="Plan"/> returned (null for SVG). Returns false if the frame needed no change.</summary>
    private protected abstract bool Transform(MagickImage image, int frameIndex, ToolParameters parameters, object? plan, ConversionLimits limits);

    /// <summary>Reported when no frame needed a change (null: write the output anyway).</summary>
    private protected virtual ToolSkip? NothingChanged => null;

    /// <summary>Writes the processed frames. Tools that decide on the result (Compress keeps it only if
    /// it is smaller) override this and may return a skip, writing nothing.</summary>
    private protected virtual ToolSkip? Write(MagickImageCollection frames, ImageFormat target, ToolParameters parameters, ConversionOptions options, uint? sourceQuality, byte[] input, Stream output, List<ConversionNote> notes)
    {
        if (frames.Count > 1)
        {
            WriteTiffPages(frames, options, output);
        }
        else
        {
            ImageConverter.Encode((MagickImage)frames[0], target, options, output, target == ImageFormat.Jpeg ? sourceQuality : null);
        }

        return null;
    }

    private protected static void WriteTiffPages(MagickImageCollection frames, ConversionOptions options, Stream output)
    {
        foreach (var frame in frames)
        {
            frame.Settings.Compression = ImageConverter.TiffCompressionFor(options);
        }

        frames.Write(output, MagickFormat.Tiff);
    }

    private ConversionOutcome Run(byte[] input, ImageFormat from, ToolRequest request, IProgress<ConversionProgress> progress, CancellationToken ct)
    {
        var original = input; // the file as given (input may be replaced by a sanitised SVG below)
        var options = request.Options;
        var target = ToolOutput.FormatFor(Declaration.Output, from);
        var notes = new List<ConversionNote>();
        if (target != from)
        {
            notes.Add(ConversionNote.OutputFormatChanged);
        }

        var settings = new MagickReadSettings { Format = ImageConverter.ToMagick(from) };
        object? plan = null;
        if (from == ImageFormat.Svg)
        {
            var svg = SvgSanitizer.Sanitize(input, SvgLongSide(request.Parameters, options));

            // A tool can ask for a far larger raster than conversions do (Resize to a long edge): refuse
            // it as too large before librsvg allocates it, not as an allocation failure afterwards.
            if (svg.Width > options.Limits.MaxSide || svg.Height > options.Limits.MaxSide || (long)svg.Width * svg.Height > options.Limits.MaxPixels)
            {
                throw new ConversionException(ConversionErrorCode.TooLarge);
            }

            if (svg.RemovedReferences > 0)
            {
                notes.Add(ConversionNote.ExternalContentSkipped);
            }

            input = svg.Svg;
            settings.Density = new Density(96, 96, DensityUnit.PixelsPerInch);
            settings.BackgroundColor = MagickColors.Transparent;
        }
        else
        {
            var header = ImageConverter.CheckHeader(input, settings, options.Limits);
            var allPages = from == ImageFormat.Tiff && target == ImageFormat.Tiff;
            if (allPages && header.Sum(f => (long)f.Width * f.Height) > MaxTotalPixels)
            {
                throw new ConversionException(ConversionErrorCode.TooLarge);
            }

            plan = Plan(allPages ? header : [header[0]], from, request.Parameters, settings, options.Limits, out var skip);
            if (skip is { } s)
            {
                return new ConversionOutcome(notes, s);
            }
        }

        ct.ThrowIfCancellationRequested();
        progress.Report(new ConversionProgress(ConversionStage.Decoding, 0.2));

        using var frames = new MagickImageCollection();
        var warnings = new List<MagickWarningException>();
        frames.Warning += (_, e) => warnings.Add(e.Exception);
        if (from == ImageFormat.Tiff && target == ImageFormat.Tiff)
        {
            frames.Read(input, settings); // every page (Q3)
        }
        else
        {
            var total = from == ImageFormat.Svg ? 1 : ImageConverter.CountFrames(input, settings);
            settings.FrameIndex = 0;
            settings.FrameCount = 1;
            frames.Read(input, settings);
            if (total > 1)
            {
                notes.Add(ConversionNote.FirstFrameOnly);
            }
        }

        ImageConverter.ThrowIfTruncated(warnings);
        if (frames.Count == 0)
        {
            throw new ConversionException(ConversionErrorCode.Corrupt);
        }

        // ImageMagick estimates a JPEG's quality from its quantisation tables when reading it.
        var sourceQuality = from == ImageFormat.Jpeg && frames[0].Quality is var q and >= 1 and <= 100 ? q : (uint?)null;

        progress.Report(new ConversionProgress(ConversionStage.Encoding, 0.6));
        var changed = false;
        for (var i = 0; i < frames.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var image = (MagickImage)frames[i];
            ImageConverter.Prepare(image, target, options);
            changed |= Transform(image, i, request.Parameters, plan, options.Limits);
            FixExif(image);
        }

        if (!changed && NothingChanged is { } unchanged)
        {
            return new ConversionOutcome(notes, unchanged);
        }

        if (Write(frames, target, request.Parameters, options, sourceQuality, original, request.Output, notes) is { } skipped)
        {
            return new ConversionOutcome(notes, skipped);
        }

        request.Output.Flush();
        progress.Report(new ConversionProgress(ConversionStage.Writing, 1));
        return new ConversionOutcome(notes);
    }

    /// <summary>
    /// The camera's embedded EXIF thumbnail shows the image before the tool ran (for Crop it would even
    /// show what was cut away), so it goes. EXIF's own pixel size is updated to the new size.
    /// </summary>
    private static void FixExif(MagickImage image)
    {
        var exif = image.GetExifProfile();
        if (exif is null)
        {
            return;
        }

        exif.RemoveThumbnail();
        if (exif.GetValue(ExifTag.PixelXDimension) is not null)
        {
            exif.SetValue(ExifTag.PixelXDimension, new Number(image.Width));
        }

        if (exif.GetValue(ExifTag.PixelYDimension) is not null)
        {
            exif.SetValue(ExifTag.PixelYDimension, new Number(image.Height));
        }

        image.SetProfile(exif);
    }
}
