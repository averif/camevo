using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using ImageMagick;
using ImageMagick.Formats;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Engines.Images;

/// <summary>
/// The Phase 1 image engine (ImageMagick for decode/encode, PDFsharp for PDF output). Works on
/// streams only. Every input is decoded with its format forced to the one detected from magic
/// bytes, so a polyglot can never steer ImageMagick to another coder.
/// </summary>
public sealed class ImageConverter : IConverter
{
    private const string ExifNs = "http://ns.adobe.com/exif/1.0/";

    private static readonly Lazy<ExifTag[]> GpsTags = new(() =>
        [.. typeof(ExifTag).GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => p.Name.StartsWith("GPS", StringComparison.Ordinal))
            .Select(p => p.GetValue(null))
            .OfType<ExifTag>()]);

    public string Id => "images";

    public IReadOnlyList<ConversionPair> Pairs => ImagePairs.All;

    public async Task<ConversionOutcome> ConvertAsync(ConversionRequest request, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(progress);
        var pair = ImagePairs.All.FirstOrDefault(p => p.From == request.From && p.To == request.To);
        if (pair is not { IsEnabled: true })
        {
            throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        MagickSetup.EnsureInitialized();
        progress.Report(new ConversionProgress(ConversionStage.Reading, 0));
        var input = await ReadAllAsync(request.Input, request.Options.Limits.MaxInputBytes, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            return Convert(input, request, progress, cancellationToken);
        }
        catch (ConversionException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (Map(ex) is { } code)
        {
            throw new ConversionException(code, ex);
        }
    }

    internal static ConversionErrorCode? Map(Exception ex) => ex switch
    {
        MagickResourceLimitErrorException => ConversionErrorCode.TooLarge,

        // Allocation failures (the sandbox's memory cap) surface as cache/resource errors.
        MagickException when IsOutOfMemory(ex.Message) => ConversionErrorCode.OutOfMemory,

        // ImageMagick reports its width/height/area limits as an image error, not a resource error.
        MagickException when ex.Message.Contains("exceeds", StringComparison.OrdinalIgnoreCase) && ex.Message.Contains("limit", StringComparison.OrdinalIgnoreCase) => ConversionErrorCode.TooLarge,
        MagickPolicyErrorException or MagickMissingDelegateErrorException => ConversionErrorCode.UnsupportedFormat,
        MagickCorruptImageErrorException or MagickCoderErrorException or MagickBlobErrorException => ConversionErrorCode.Corrupt,
        MagickException => ConversionErrorCode.Corrupt,
        OutOfMemoryException or InsufficientMemoryException => ConversionErrorCode.OutOfMemory,
        XmlException => ConversionErrorCode.Corrupt,
        InvalidOperationException or ArgumentException or NotSupportedException => ConversionErrorCode.Internal,
        _ => null,
    };

    private static bool IsOutOfMemory(string message) =>
        message.Contains("memory allocation failed", StringComparison.OrdinalIgnoreCase)
        || message.Contains("cache resources exhausted", StringComparison.OrdinalIgnoreCase)
        || message.Contains("unable to extend", StringComparison.OrdinalIgnoreCase)
        || message.Contains("unable to allocate", StringComparison.OrdinalIgnoreCase);

    internal static async Task<byte[]> ReadAllAsync(Stream input, long maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                throw new ConversionException(ConversionErrorCode.TooLarge);
            }

            buffer.Write(chunk, 0, read);
        }

        if (buffer.Length == 0)
        {
            throw new ConversionException(ConversionErrorCode.Corrupt);
        }

        return buffer.ToArray();
    }

    private static ConversionOutcome Convert(byte[] input, ConversionRequest request, IProgress<ConversionProgress> progress, CancellationToken ct)
    {
        var notes = new List<ConversionNote>();
        var options = request.Options;
        var allPages = request.To == ImageFormat.Pdf && request.From == ImageFormat.Tiff;
        using var frames = Decode(ref input, request.From, allPages, options, notes, progress, ct);

        ct.ThrowIfCancellationRequested();
        progress.Report(new ConversionProgress(ConversionStage.Encoding, 0.6));

        if (request.To == ImageFormat.Pdf)
        {
            PdfWriter.Write(ToPdfPages(frames, request.From, input, options, ct), request.Output);
        }
        else
        {
            var image = (MagickImage)frames[0];
            Prepare(image, request.To, options);
            Encode(image, request.To, options, request.Output);
        }

        request.Output.Flush();
        progress.Report(new ConversionProgress(ConversionStage.Writing, 1));
        return new ConversionOutcome(notes);
    }

    /// <summary>
    /// Decodes with every Phase 1 safeguard: the decoder forced to the detected format, SVG sanitised
    /// (<paramref name="input"/> is replaced by the sanitised SVG), the header checked before any pixels
    /// exist, every TIFF page when <paramref name="allPages"/>, otherwise the first frame with a note,
    /// and cut-off files refused.
    /// </summary>
    internal static MagickImageCollection Decode(ref byte[] input, ImageFormat from, bool allPages, ConversionOptions options, List<ConversionNote> notes, IProgress<ConversionProgress> progress, CancellationToken ct)
    {
        var settings = new MagickReadSettings { Format = ToMagick(from) };

        if (from == ImageFormat.Svg)
        {
            var svg = SvgSanitizer.Sanitize(input, options.SvgLongSide);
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
            CheckHeader(input, settings, options.Limits);
        }

        ct.ThrowIfCancellationRequested();
        progress.Report(new ConversionProgress(ConversionStage.Decoding, 0.2));

        var frames = new MagickImageCollection();
        try
        {
            var warnings = new List<MagickWarningException>();
            frames.Warning += (_, e) => warnings.Add(e.Exception);
            if (allPages)
            {
                frames.Read(input, settings);
            }
            else
            {
                var total = from == ImageFormat.Svg ? 1 : CountFrames(input, settings);
                settings.FrameIndex = 0;
                settings.FrameCount = 1;
                frames.Read(input, settings);
                if (total > 1 && !notes.Contains(ConversionNote.FirstFrameOnly))
                {
                    notes.Add(ConversionNote.FirstFrameOnly);
                }
            }

            ThrowIfTruncated(warnings);
            if (frames.Count == 0)
            {
                throw new ConversionException(ConversionErrorCode.Corrupt);
            }

            return frames;
        }
        catch
        {
            frames.Dispose();
            throw;
        }
    }

    /// <summary>One PDF page per decoded frame (JPEG passed through untouched when it can be).</summary>
    internal static List<PdfPage> ToPdfPages(MagickImageCollection frames, ImageFormat from, byte[] input, ConversionOptions options, CancellationToken ct)
    {
        var pages = new List<PdfPage>();
        foreach (var frame in frames)
        {
            ct.ThrowIfCancellationRequested();
            pages.Add(ToPdfPage((MagickImage)frame, from, input, frames.Count == 1, options));
        }

        return pages;
    }

    /// <summary>Size and EXIF orientation of one frame, read from the header (no pixels decoded).</summary>
    internal readonly record struct HeaderFrame(uint Width, uint Height, OrientationType Orientation)
    {
        /// <summary>Orientations 5-8 swap width and height when shown upright.</summary>
        public bool SwapsSides => Orientation is OrientationType.LeftTop or OrientationType.RightTop or OrientationType.RightBottom or OrientationType.LeftBottom;

        public uint UprightWidth => SwapsSides ? Height : Width;

        public uint UprightHeight => SwapsSides ? Width : Height;
    }

    internal static IReadOnlyList<HeaderFrame> CheckHeader(byte[] input, MagickReadSettings settings, ConversionLimits limits)
    {
        // libpng rejects absurd IHDR sizes as "invalid" before ImageMagick can report them, which
        // would read as "damaged". Check the PNG header ourselves so the user hears "too large".
        if (settings.Format == MagickFormat.Png && input.Length >= 24 && input.AsSpan(12, 4).SequenceEqual("IHDR"u8))
        {
            var w = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(input.AsSpan(16, 4));
            var h = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(input.AsSpan(20, 4));
            if (w > limits.MaxSide || h > limits.MaxSide || (long)w * h > limits.MaxPixels)
            {
                throw new ConversionException(ConversionErrorCode.TooLarge);
            }
        }

        // Ping reads only headers: dimensions are validated before any pixel buffer exists.
        using var pinged = new MagickImageCollection();
        pinged.Ping(input, settings);
        if (pinged.Count > limits.MaxPages)
        {
            throw new ConversionException(ConversionErrorCode.TooLarge);
        }

        foreach (var f in pinged)
        {
            if (f.Width == 0 || f.Height == 0)
            {
                throw new ConversionException(ConversionErrorCode.Corrupt);
            }

            if (f.Width > limits.MaxSide || f.Height > limits.MaxSide || (long)f.Width * f.Height > limits.MaxPixels)
            {
                throw new ConversionException(ConversionErrorCode.TooLarge);
            }
        }

        return [.. pinged.Select(f => new HeaderFrame(f.Width, f.Height, f.Orientation))];
    }

    internal static int CountFrames(byte[] input, MagickReadSettings settings)
    {
        using var pinged = new MagickImageCollection();
        pinged.Ping(input, settings);
        return pinged.Count;
    }

    // libjpeg and friends report a cut-off file as a *warning* and fill the rest with grey. A file
    // that ends early is reported as a failure instead of producing a silently damaged output.
    internal static void ThrowIfTruncated(List<MagickWarningException> warnings)
    {
        foreach (var w in warnings)
        {
            var m = w.Message;
            if (m.Contains("premature end", StringComparison.OrdinalIgnoreCase)
                || m.Contains("truncat", StringComparison.OrdinalIgnoreCase)
                || m.Contains("unexpected end", StringComparison.OrdinalIgnoreCase)
                || m.Contains("insufficient image data", StringComparison.OrdinalIgnoreCase)
                || m.Contains("read error", StringComparison.OrdinalIgnoreCase))
            {
                throw new ConversionException(ConversionErrorCode.Truncated, w);
            }
        }
    }

    /// <summary>Orientation, colour, metadata and alpha handling shared by every target.</summary>
    internal static void Prepare(MagickImage image, ImageFormat target, ConversionOptions o)
    {
        image.AutoOrient();

        // Auto-orienting some orientations (7, transverse) leaves a page (virtual canvas) offset, which
        // TIFF output wrote as XPosition/YPosition (found in Phase 2; PageOffsetTests).
        image.ResetPage();
        ResetOrientationMetadata(image);

        var keepIcc = o.ColorHandling == ColorHandling.KeepOriginalProfile ? image.GetColorProfile() : null;
        if (o.ColorHandling == ColorHandling.ConvertToSrgb)
        {
            ToSrgb(image);
        }

        if (!o.KeepMetadata)
        {
            image.Strip();
            if (keepIcc is not null)
            {
                image.SetProfile(keepIcc);
            }
        }
        else if (o.RemoveLocation)
        {
            RemoveLocation(image);
        }

        if (target == ImageFormat.Jpeg && image.HasAlpha)
        {
            var bg = o.JpegBackground;
            image.BackgroundColor = new MagickColor((ushort)(bg.R * 257), (ushort)(bg.G * 257), (ushort)(bg.B * 257));
            image.Alpha(AlphaOption.Remove);
            image.Alpha(AlphaOption.Off);
        }
    }

    private static void ToSrgb(MagickImage image)
    {
        var profile = image.GetColorProfile();
        if (profile is not null)
        {
            image.TransformColorSpace(ColorProfiles.SRGB, ColorTransformMode.HighRes);
            image.RemoveProfile("icc"); // untagged = sRGB; keeps files small
            image.RemoveProfile("icm");
        }
        else if (image.ColorSpace == ColorSpace.CMYK)
        {
            image.TransformColorSpace(ColorProfiles.USWebCoatedSWOP, ColorProfiles.SRGB, ColorTransformMode.HighRes);
            image.RemoveProfile("icc");
        }
        else if (image.ColorSpace is not (ColorSpace.sRGB or ColorSpace.Gray or ColorSpace.LinearGray))
        {
            image.ColorSpace = ColorSpace.sRGB;
        }
    }

    private static void RemoveLocation(MagickImage image)
    {
        var exif = image.GetExifProfile();
        if (exif is not null)
        {
            // Named GPS tags, plus GPS tags Magick.NET has no name for (it shows them as their number,
            // e.g. "31" = GPSHPositioningError on iPhone HEIC). GPS tag ids are 0x00-0x1F; every
            // non-GPS EXIF tag in that range has a name, so an unnamed tag there is GPS.
            // (ExifProfile.Parts / AllowedIfds were tested and do NOT drop the GPS section on write.)
            var unnamedGps = exif.Values
                .Where(v => int.TryParse(v.Tag.ToString(), out var id) && id is >= 0 and <= 0x1F)
                .Select(v => v.Tag)
                .ToList();
            var named = GpsTags.Value.Where(t => exif.Values.Any(v => v.Tag == t)).ToList();
            if (named.Count + unnamedGps.Count > 0)
            {
                foreach (var tag in named.Concat(unnamedGps))
                {
                    exif.RemoveValue(tag);
                }

                image.SetProfile(exif);
            }
        }

        // ImageMagick also keeps EXIF values as image properties ("exif:GPSLatitude", ...) and writes
        // them into PNG text chunks: remove those too (found with real iPhone HEIC -> PNG).
        foreach (var name in image.AttributeNames.Where(n => n.StartsWith("exif:GPS", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            image.RemoveAttribute(name);
        }

        var xmp = image.GetProfile("xmp");
        if (xmp is null)
        {
            return;
        }

        var cleaned = RemoveXmpGps(xmp.ToByteArray());
        image.RemoveProfile("xmp");
        if (cleaned is not null)
        {
            image.SetProfile(new ImageProfile("xmp", cleaned));
        }

        // If the XMP could not be parsed it is dropped entirely: location privacy wins over keeping it.
    }

    /// <summary>
    /// After the pixels are upright, every orientation record must say "normal" (1), or a viewer rotates
    /// the output a second time. ImageMagick updates the EXIF tag itself but leaves XMP tiff:Orientation
    /// (written by Windows, Lightroom, phones) untouched — found in manual testing.
    /// </summary>
    private static void ResetOrientationMetadata(MagickImage image)
    {
        image.Orientation = OrientationType.TopLeft;
        var exif = image.GetExifProfile();
        if (exif?.GetValue(ExifTag.Orientation) is { } tag && tag.Value != 1)
        {
            exif.SetValue(ExifTag.Orientation, (ushort)1);
            image.SetProfile(exif);
        }

        var xmp = image.GetProfile("xmp");
        if (xmp is null)
        {
            return;
        }

        var fixedXmp = ResetXmpOrientation(xmp.ToByteArray());
        image.RemoveProfile("xmp");
        if (fixedXmp is not null)
        {
            image.SetProfile(new ImageProfile("xmp", fixedXmp));
        }

        // Unparseable XMP is dropped: a stale rotation hint is worse than losing the packet.
    }

    /// <summary>Sets every tiff:Orientation (attribute or element form) to 1. Returns null if the XMP
    /// can't be parsed.</summary>
    internal static byte[]? ResetXmpOrientation(byte[] xmp)
    {
        try
        {
            using var stream = new MemoryStream(xmp, writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            XNamespace tiff = "http://ns.adobe.com/tiff/1.0/";
            var changed = false;
            foreach (var a in doc.Descendants().Attributes(tiff + "Orientation").Where(a => a.Value.Trim() != "1"))
            {
                a.Value = "1";
                changed = true;
            }

            foreach (var e in doc.Descendants(tiff + "Orientation").Where(e => e.Value.Trim() != "1"))
            {
                e.Value = "1";
                changed = true;
            }

            if (!changed)
            {
                return xmp;
            }

            using var output = new MemoryStream();
            using (var writer = XmlWriter.Create(output, new XmlWriterSettings { OmitXmlDeclaration = true, Encoding = new System.Text.UTF8Encoding(false) }))
            {
                doc.Save(writer);
            }

            return output.ToArray();
        }
        catch (XmlException)
        {
            return null;
        }
    }

    internal static byte[]? RemoveXmpGps(byte[] xmp)
    {
        try
        {
            using var stream = new MemoryStream(xmp, writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            XNamespace exifNs = ExifNs;
            doc.Descendants().Where(e => e.Name.Namespace == exifNs && e.Name.LocalName.StartsWith("GPS", StringComparison.Ordinal)).Remove();
            doc.Descendants().Attributes().Where(a => a.Name.Namespace == exifNs && a.Name.LocalName.StartsWith("GPS", StringComparison.Ordinal)).Remove();
            using var output = new MemoryStream();
            using (var writer = XmlWriter.Create(output, new XmlWriterSettings { OmitXmlDeclaration = true, Encoding = new System.Text.UTF8Encoding(false) }))
            {
                doc.Save(writer);
            }

            return output.ToArray();
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>Encodes with the format's settings. <paramref name="jpegQuality"/> overrides the JPEG
    /// setting (tools re-encode JPEGs at the source's own estimated quality; Phase 2 Q5).</summary>
    internal static void Encode(MagickImage image, ImageFormat target, ConversionOptions o, Stream output, uint? jpegQuality = null)
    {
        switch (target)
        {
            case ImageFormat.Jpeg:
                image.Quality = jpegQuality is { } q ? Math.Clamp(q, 1u, 100u) : (uint)Math.Clamp(o.JpegQuality, 1, 100);
                image.Write(output, MagickFormat.Jpeg);
                break;
            case ImageFormat.Png:
                image.Write(output, new PngWriteDefines { CompressionLevel = (uint)Math.Clamp(o.PngCompressionLevel, 0, 9) });
                break;
            case ImageFormat.WebP:
                image.Quality = (uint)Math.Clamp(o.WebPQuality, 1, 100);
                image.Write(output, new WebPWriteDefines { Lossless = o.WebPLossless });
                break;
            case ImageFormat.Tiff:
                image.Settings.Compression = TiffCompressionFor(o);
                image.Write(output, MagickFormat.Tiff);
                break;
            case ImageFormat.Avif:
                image.Quality = (uint)Math.Clamp(o.AvifQuality, 1, 100);
                image.Settings.SetDefine(MagickFormat.Heic, "speed", o.AvifSpeed switch
                {
                    AvifSpeed.Best => 4,
                    AvifSpeed.Fast => 8,
                    _ => 6,
                });
                image.Write(output, MagickFormat.Avif);
                break;
            default:
                throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }
    }

    internal static CompressionMethod TiffCompressionFor(ConversionOptions o) => o.TiffCompression switch
    {
        TiffCompression.None => CompressionMethod.NoCompression,
        TiffCompression.Zip => CompressionMethod.Zip,
        _ => CompressionMethod.LZW,
    };

    private static PdfPage ToPdfPage(MagickImage image, ImageFormat from, byte[] original, bool singleFrame, ConversionOptions o)
    {
        var dpi = Dpi(image);
        if (from == ImageFormat.Jpeg && singleFrame && o.PdfImageMode == PdfImageMode.Lossless && CanPassThroughJpeg(image, o))
        {
            // Original JPEG bytes, no recompression (no rotation, colour or privacy change needed).
            return new PdfPage(original, (int)image.Width, (int)image.Height, dpi);
        }

        Prepare(image, o.PdfImageMode == PdfImageMode.SmallerJpeg && !image.HasAlpha ? ImageFormat.Jpeg : ImageFormat.Png, o);
        using var ms = new MemoryStream();
        if (o.PdfImageMode == PdfImageMode.SmallerJpeg && !image.HasAlpha)
        {
            image.Quality = 90;
            image.Write(ms, MagickFormat.Jpeg);
        }
        else
        {
            // Truecolour 8-bit PNG: PDFsharp cannot import palette (indexed) PNGs, which ImageMagick
            // picks automatically for images with few colours.
            image.Write(ms, image.HasAlpha ? MagickFormat.Png32 : MagickFormat.Png24);
        }

        return new PdfPage(ms.ToArray(), (int)image.Width, (int)image.Height, dpi);
    }

    private static bool CanPassThroughJpeg(MagickImage image, ConversionOptions o)
    {
        var upright = image.Orientation is OrientationType.TopLeft or OrientationType.Undefined;
        var plainColour = image.ColorSpace is ColorSpace.sRGB or ColorSpace.Gray && image.GetColorProfile() is null;
        var noLocation = !o.RemoveLocation || image.GetExifProfile() is not { } exif || !GpsTags.Value.Any(t => exif.Values.Any(v => v.Tag == t));
        var metadataOk = o.KeepMetadata || (image.GetExifProfile() is null && image.GetProfile("xmp") is null);
        return upright && plainColour && noLocation && metadataOk;
    }

    private static double Dpi(MagickImage image)
    {
        var d = image.Density;
        var dpi = d.Units switch
        {
            DensityUnit.PixelsPerInch => d.X,
            DensityUnit.PixelsPerCentimeter => d.X * 2.54,
            _ => 0,
        };
        return dpi is >= 10 and <= 2400 ? dpi : 72;
    }

    internal static MagickFormat ToMagick(ImageFormat f) => f switch
    {
        ImageFormat.Jpeg => MagickFormat.Jpeg,
        ImageFormat.Png => MagickFormat.Png,
        ImageFormat.WebP => MagickFormat.WebP,
        ImageFormat.Heic => MagickFormat.Heic,
        ImageFormat.Tiff => MagickFormat.Tiff,
        ImageFormat.Avif => MagickFormat.Avif,
        ImageFormat.Svg => MagickFormat.Rsvg, // librsvg directly: never the Inkscape delegate or the internal MSVG renderer
        ImageFormat.Bmp => MagickFormat.Bmp,
        _ => throw new ConversionException(ConversionErrorCode.UnsupportedFormat),
    };
}
