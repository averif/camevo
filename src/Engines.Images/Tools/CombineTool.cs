using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;

namespace WheelConvt.Engines.Images.Tools;

/// <summary>
/// Combine images into one PDF (PHASE2_PLAN.md section 6). Inputs arrive in page order (the app sorts
/// them naturally by name). Each image is decoded with every Phase 1 safeguard, turned into its PDF
/// page(s) and released before the next one is read, so memory holds one decoded image at a time plus
/// the embedded (compressed) data PDFsharp keeps until saving, which is capped. Multi-page TIFFs give
/// every page; animations give their first frame with a note. A damaged, cut-off, unsupported or
/// too-large image is left out and reported in <see cref="ConversionOutcome.FailedInputs"/>; the rest
/// are combined (owner decision 2026-10-24). If no image is usable the job fails with the first reason.
/// </summary>
public sealed class CombineTool : IImageTool
{
    /// <summary>Most pages in one PDF (multi-page TIFFs can add many pages per input).</summary>
    public const int MaxPages = 2_000;

    /// <summary>
    /// Most embedded image data, all pages together (risk R2). Measured in T6: in the real sandbox (2 GB
    /// cap) 597 MB of distinct photo pages combined fine; larger jobs could not be tried on the build
    /// PC (each needs that much temp disk). In process, peak memory was 4.5-6x the PDF including the
    /// test's own buffers. The cap stays below what was verified.
    /// </summary>
    public const long DefaultMaxEmbeddedBytes = 512L * 1024 * 1024;

    private readonly long _maxEmbeddedBytes;

    public CombineTool()
        : this(DefaultMaxEmbeddedBytes)
    {
    }

    internal CombineTool(long maxEmbeddedBytes)
    {
        _maxEmbeddedBytes = maxEmbeddedBytes;
        Declaration = ImageToolDeclarations.All.Single(d => d.Id == ImageToolId.Combine);
    }

    public ToolDeclaration Declaration { get; }

    public async Task<ConversionOutcome> RunAsync(ToolRequest request, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(progress);
        if (request.Parameters is not CombineParameters parameters || parameters.Validate() != ToolParameterError.None
            || request.Inputs.Count < Declaration.MinFiles || request.Inputs.Count > Declaration.MaxFiles)
        {
            throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
        }

        if (request.Inputs.Any(i => !Declaration.Inputs.Contains(i.Format)))
        {
            throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        MagickSetup.EnsureInitialized();
        var notes = new List<ConversionNote>();
        var failed = new List<InputFailure>();
        long embedded = 0;

        // PDFsharp needs a seekable stream: a temp file in this process's own temp folder (inside the
        // sandbox, Windows redirects it to the container's Temp). It is deleted when closed, also if
        // the worker is killed.
        var tempPath = Path.Combine(Path.GetTempPath(), "wcvt-combine-" + Guid.NewGuid().ToString("N") + ".pdf");
        await using var temp = new FileStream(tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
        using var builder = new PdfBuilder();
        try
        {
            for (var i = 0; i < request.Inputs.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress.Report(new ConversionProgress(ConversionStage.Decoding, (double)i / request.Inputs.Count * 0.9));
                var input = request.Inputs[i];
                List<PdfPage> pages;
                try
                {
                    var bytes = await ImageConverter.ReadAllAsync(input.Content, request.Options.Limits.MaxInputBytes, cancellationToken).ConfigureAwait(false);
                    pages = Pages(bytes, input.Format, request.Options, notes, cancellationToken);
                }
                catch (Exception ex) when (PerImageFailure(ex) is { } code)
                {
                    failed.Add(new InputFailure(i, code)); // this image only: leave it out, carry on
                    continue;
                }

                foreach (var page in pages)
                {
                    embedded += page.EncodedImage.LongLength;
                    if (embedded > _maxEmbeddedBytes || builder.PageCount >= MaxPages)
                    {
                        throw new ConversionException(ConversionErrorCode.TooLarge);
                    }

                    builder.Add(page, parameters.PageSize);
                }
            }

            if (builder.PageCount == 0)
            {
                throw new ConversionException(failed[0].Code); // nothing usable to combine
            }

            progress.Report(new ConversionProgress(ConversionStage.Encoding, 0.9));
            builder.Save(temp);
        }
        catch (ConversionException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (IOException ex)
        {
            // The temp PDF couldn't be written (e.g. the disk is full): a typed error, not "internal".
            throw new ConversionException(ConversionErrorCode.CannotWriteOutput, ex);
        }
        catch (Exception ex) when (ImageConverter.Map(ex) is { } code)
        {
            throw new ConversionException(code, ex);
        }

        temp.Position = 0;
        await temp.CopyToAsync(request.Output, cancellationToken).ConfigureAwait(false);
        await request.Output.FlushAsync(cancellationToken).ConfigureAwait(false);
        progress.Report(new ConversionProgress(ConversionStage.Writing, 1));
        return new ConversionOutcome(notes, FailedInputs: failed.Count == 0 ? null : failed);
    }

    /// <summary>The reason to leave one image out, or null if the problem stops the whole job
    /// (cancel, out of memory, the job's own limits, a write failure).</summary>
    private static ConversionErrorCode? PerImageFailure(Exception ex)
    {
        var code = ex switch
        {
            ConversionException c => c.Code,
            OperationCanceledException or IOException => (ConversionErrorCode?)null,
            _ => ImageConverter.Map(ex),
        };
        return code is { } c2 && InputFailure.IsPerImage(c2) ? c2 : null;
    }

    private static List<PdfPage> Pages(byte[] bytes, ImageFormat format, ConversionOptions options, List<ConversionNote> notes, CancellationToken ct)
    {
        using var frames = ImageConverter.Decode(ref bytes, format, allPages: format == ImageFormat.Tiff, options, notes, new Progress<ConversionProgress>(), ct);
        return ImageConverter.ToPdfPages(frames, format, bytes, options, ct);
    }
}
