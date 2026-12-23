using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Pipeline;

public sealed class DataBatchPipeline(IDataRunner runner, IOutputFileFactory outputs, IAllowanceGate gate, int parallel)
{
    public Task<BatchSummary> ConvertAsync(WheelItem item, IReadOnlyList<SelectedFile> files, OutputLocation location,
        string? folder, IProgress<BatchProgress> progress, CancellationToken ct) =>
        RunAsync(files, item.FileIndexes, item.Skipped, item.DataTarget ?? throw new ArgumentException(nameof(item)),
            null, 0, location, folder, progress, ct);

    public Task<BatchSummary> ToolAsync(ToolChoice choice, IReadOnlyList<SelectedFile> files, OutputLocation location,
        string? folder, IProgress<BatchProgress> progress, CancellationToken ct)
    {
        var tool = choice.Item.Operation ?? throw new ArgumentException(nameof(choice));
        var shift = tool == DataTool.Shift ? DataFormats.Shifts[choice.DataPreset] : 0;
        return RunAsync(files, choice.Item.FileIndexes, choice.Item.Skipped, DataFormat.Unknown, tool, shift, location, folder, progress, ct, choice.Pdf);
    }

    private async Task<BatchSummary> RunAsync(IReadOnlyList<SelectedFile> files, IReadOnlyList<int> indexes,
        IReadOnlyList<SkippedFile> excluded, DataFormat target, DataTool? tool, int shift, OutputLocation location,
        string? folder, IProgress<BatchProgress> progress, CancellationToken ct, PdfOptions? pdf = null)
    {
        if (location == OutputLocation.ChosenFolder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        }

        string Destination(string path) => location == OutputLocation.ChosenFolder ? folder! : Path.GetDirectoryName(Path.GetFullPath(path))!;
        var skipped = excluded.ToDictionary(s => s.Index, s => s.Reason);
        if (tool == DataTool.PdfMerge)
        {
            var results = excluded.Select(s => new FileResult(s.Index, FileOutcome.Skipped, MediaSkip: s.Reason)).ToList();
            try
            {
                if (indexes.Count is < 2 or > 64 || indexes.Distinct().Count() != indexes.Count)
                {
                    throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
                }
                using var bundle = new MemoryStream();
                using var writer = new BinaryWriter(bundle, Encoding.UTF8, true);
                writer.Write(indexes.Count);
                var completed = skipped.Count;
                foreach (var i in indexes)
                {
                    ct.ThrowIfCancellationRequested();
                    await using var input = SourceFile.OpenRead(files[i].Path);
                    if (input.Length > DataFormats.MaxInput - bundle.Length - 4)
                    {
                        throw new ConversionException(ConversionErrorCode.TooLarge);
                    }
                    writer.Write((int)input.Length);
                    await input.CopyToAsync(bundle, ct);
                    progress.Report(new BatchProgress(++completed, files.Count));
                }
                bundle.Position = 0;
                await AllowAsync(ct);
                var merged = await runner.RunDataAsync(new DataJob(DataFormat.Pdf, DataFormat.Pdf, tool), bundle, ct);
                var first = files[indexes[0]].Path;
                var root = Destination(first);
                using var output = outputs.Create(root);
                await output.Stream.WriteAsync(merged, ct);
                ct.ThrowIfCancellationRequested();
                results.Add(Commit(indexes[0], output, OutputNamer.Candidates(first, root, DataFormat.Pdf, $" ({tool.Value.Label()})"), []));
                results.AddRange(indexes.Skip(1).Select(i => new FileResult(i, FileOutcome.Succeeded)));
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                results.AddRange(indexes.Select(i => Failure(i, ex)));
            }
            return new BatchSummary(results);
        }
        if (tool == DataTool.Pack)
        {
            var results = excluded.Select(s => new FileResult(s.Index, FileOutcome.Skipped, MediaSkip: s.Reason)).ToList();
            try
            {
                if (indexes.Count is 0 or > DataFormats.MaxEntries)
                {
                    throw new ConversionException(ConversionErrorCode.TooLarge);
                }

                var first = files[indexes[0]].Path;
                var root = Destination(first);
                await AllowAsync(ct);
                using var output = outputs.Create(root);
                using (var zip = new ZipArchive(output.Stream, ZipArchiveMode.Create, true))
                {
                    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var completed = skipped.Count;
                    foreach (var i in indexes)
                    {
                        ct.ThrowIfCancellationRequested();
                        var path = files[i].Path;
                        await using var source = SourceFile.OpenRead(path);
                        var name = Path.GetFileName(path);
                        for (var n = 1; !names.Add(name); n++)
                        {
                            name = $"{Path.GetFileNameWithoutExtension(path)} ({n}){Path.GetExtension(path)}";
                        }

                        using var entry = zip.CreateEntry(ArchiveNames.Validate(name), CompressionLevel.Fastest).Open();
                        await source.CopyToAsync(entry, ct);
                        progress.Report(new BatchProgress(++completed, files.Count));
                    }
                }

                ct.ThrowIfCancellationRequested();
                results.Add(Commit(indexes[0], output, OutputNamer.Candidates(first, root, DataFormat.Zip), []));
                results.AddRange(indexes.Skip(1).Select(i => new FileResult(i, FileOutcome.Succeeded)));
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                results.AddRange(indexes.Select(i => Failure(i, ex)));
            }

            return new BatchSummary(results);
        }

        var extra = new ConcurrentBag<FileResult>();
        var summary = await BatchPipeline.RunFilesAsync([.. files.Select(f => f.Path)], Math.Clamp(parallel, 1, 2), progress, ct,
            async (index, path, token) =>
            {
                if (skipped.TryGetValue(index, out var reason))
                {
                    return new FileResult(index, FileOutcome.Skipped, MediaSkip: reason);
                }

                try
                {
                    var from = files[index].Data;
                    var to = tool is not null && tool != DataTool.Extract ? from : target;
                    var root = Destination(path);
                    await using var source = SourceFile.OpenRead(path);
                    await AllowAsync(token);
                    var bytes = await runner.RunDataAsync(new DataJob(from, to, tool, shift, pdf), source, token);
                    token.ThrowIfCancellationRequested();
                    if (tool == DataTool.PdfCompress && bytes.LongLength >= source.Length)
                    {
                        return new FileResult(index, FileOutcome.Skipped, ToolSkip: ToolSkip.NotSmaller);
                    }
                    if (tool is DataTool.Extract or DataTool.PdfSplit || to is DataFormat.Jpg or DataFormat.Png)
                    {
                        var entries = DecodeEntries(bytes);
                        for (var i = 0; i < entries.Count; i++)
                        {
                            var entry = entries[i];
                            using var member = outputs.Create(root);
                            await member.Stream.WriteAsync(entry.Bytes, token);
                            token.ThrowIfCancellationRequested();
                            var saved = tool == DataTool.Extract
                                ? Commit(index, member, OutputNamer.Extracted(entry.Name, root), [ConversionNote.FlatExtraction])
                                : Commit(index, member, OutputNamer.Candidates(path, root, to, $" ({i + 1:D3})"), Notes(from, to));
                            if (i == entries.Count - 1)
                            {
                                return saved;
                            }

                            extra.Add(saved);
                        }
                    }

                    using var output = outputs.Create(root);
                    await output.Stream.WriteAsync(bytes, token);
                    token.ThrowIfCancellationRequested();
                    var suffix = tool == DataTool.Shift ? $" ({UserMessages.Text("Data_ShiftSuffix")})" : tool is { } pdfTool ? $" ({pdfTool.Label()})" : "";
                    return Commit(index, output, OutputNamer.Candidates(path, root, to, suffix), Notes(from, to));
                }
                catch (Exception ex) when (IsExpected(ex))
                {
                    return Failure(index, ex);
                }
            });
        return new BatchSummary([.. summary.Files, .. extra]);
    }

    private async Task AllowAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!await gate.TryConsumeAsync(ct))
        {
            throw new ConversionException(ConversionErrorCode.AllowanceExhausted);
        }
    }

    // The entire worker response is untrusted. Validate lengths and all relative names before opening any output.
    private static List<(string Name, ReadOnlyMemory<byte> Bytes)> DecodeEntries(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, false);
        using var reader = new BinaryReader(input);
        var count = reader.ReadInt32();
        if (count is <= 0 or > DataFormats.MaxEntries)
        {
            throw new ConversionException(ConversionErrorCode.UnsafeArchive);
        }

        var result = new List<(string, ReadOnlyMemory<byte>)>();
        var utf8 = new UTF8Encoding(false, true);
        for (var i = 0; i < count; i++)
        {
            var n = reader.ReadInt32();
            if (n is < 1 or > 1024)
            {
                throw new ConversionException(ConversionErrorCode.UnsafeArchive);
            }

            var name = ArchiveNames.Validate(utf8.GetString(reader.ReadBytes(n)));
            var length = reader.ReadInt32();
            if (length < 0 || length > input.Length - input.Position)
            {
                throw new ConversionException(ConversionErrorCode.UnsafeArchive);
            }

            result.Add((name, bytes.AsMemory((int)input.Position, length)));
            input.Position += length;
        }

        if (input.Position != input.Length)
        {
            throw new ConversionException(ConversionErrorCode.UnsafeArchive);
        }

        return result;
    }

    private static ConversionNote[] Notes(DataFormat from, DataFormat to) => from switch
    {
        DataFormat.Ppt or DataFormat.Pptx => [ConversionNote.SlideLayout],
        DataFormat.Pdf when to == DataFormat.Pptx => [ConversionNote.PdfSlides],
        DataFormat.Pdf when to is DataFormat.Pdf or DataFormat.Jpg or DataFormat.Png => [],
        DataFormat.Pdf => [ConversionNote.PdfText],
        _ when from.Archive() || from.Subtitle() => [],
        DataFormat.Xls or DataFormat.Xlsx or DataFormat.Ods or DataFormat.Csv or DataFormat.Tsv =>
            to is DataFormat.Csv or DataFormat.Tsv ? [ConversionNote.SheetValues, ConversionNote.FirstSheet] : [ConversionNote.SheetValues],
        _ => [ConversionNote.DataTextOnly],
    };

    private static FileResult Commit(int index, ISafeOutputFile output, IEnumerable<string> candidates, ConversionNote[] notes)
    {
        var length = output.Stream.Length;
        var path = output.Commit(candidates);
        return new FileResult(index, FileOutcome.Succeeded, path, Notes: notes, OutputLength: length, OutputWrittenUtc: File.GetLastWriteTimeUtc(path));
    }

    private static bool IsExpected(Exception ex) => ex is ConversionException or IOException or UnauthorizedAccessException
        or OperationCanceledException or DecoderFallbackException or InvalidDataException;

    private static FileResult Failure(int index, Exception ex)
    {
        var code = ex switch
        {
            ConversionException error => error.Code,
            OperationCanceledException => ConversionErrorCode.Cancelled,
            DecoderFallbackException or InvalidDataException or EndOfStreamException => ConversionErrorCode.UnsafeArchive,
            IOException io when (io.HResult & 0xffff) is 39 or 112 => ConversionErrorCode.DiskFull,
            _ => ConversionErrorCode.CannotWriteOutput,
        };
        return new FileResult(index, code switch
        {
            ConversionErrorCode.Cancelled => FileOutcome.Cancelled,
            ConversionErrorCode.AllowanceExhausted => FileOutcome.Skipped,
            _ => FileOutcome.Failed,
        }, Error: code);
    }
}
