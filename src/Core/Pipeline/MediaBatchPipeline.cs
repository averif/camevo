using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Pipeline;

/// <summary>Both engines recheck the locked input and consume the allowance once per conversion.</summary>
public sealed class MediaBatchPipeline(IConverter<AudioPair, AudioRequest> audio, IConverter<VideoPair, VideoRequest> video,
    IOutputFileFactory outputs, int maxParallel)
{
    public Task<BatchSummary> RunAsync(WheelItem item, IReadOnlyList<SelectedFile> files, OutputLocation location,
        string? outputFolder, IProgress<BatchProgress> progress, CancellationToken cancellationToken)
    {
        if ((item.AudioTarget is null) == (item.VideoTarget is null) || item.Target is not null)
        {
            throw new ArgumentException("Expected one media target.", nameof(item));
        }

        return RunBatchAsync(item.FileIndexes, item.Skipped, files, location, outputFolder, progress, cancellationToken, item, null);
    }

    public Task<BatchSummary> EditAsync(ToolChoice choice, IReadOnlyList<SelectedFile> files, OutputLocation location,
        string? outputFolder, IProgress<BatchProgress> progress, CancellationToken cancellationToken)
    {
        if (choice.Sound is { } sound)
        {
            if (choice.Edit is not null || sound.Tool == AudioTool.Merge || choice.Item.Audio?.Tool != sound.Tool || audio is not IAudioEditor)
            {
                throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
            }

            sound.Validate();
            return RunBatchAsync(choice.Item.FileIndexes, choice.Item.Skipped, files, location, outputFolder, progress, cancellationToken, null, null, sound);
        }

        if (choice.Edit is not { } edit || edit.Tool == VideoTool.Merge || choice.Item.Video?.Tool != edit.Tool || video is not IVideoEditor)
        {
            throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
        }

        edit.Validate();
        return RunBatchAsync(choice.Item.FileIndexes, choice.Item.Skipped, files, location, outputFolder, progress, cancellationToken, null, edit);
    }

    public async Task<BatchSummary> MergeAsync(ToolChoice choice, IReadOnlyList<SelectedFile> files, IReadOnlyList<int> order,
        OutputLocation location, string? outputFolder, IProgress<BatchProgress> progress, CancellationToken cancellationToken)
    {
        var audioMerge = choice.Edit is null && choice.Sound is { Tool: AudioTool.Merge, Preset: AudioPreset.Order } && choice.Item.Audio?.Tool == AudioTool.Merge;
        var videoMerge = choice.Sound is null && choice.Edit is { Tool: VideoTool.Merge, Preset: VideoPreset.Order } && choice.Item.Video?.Tool == VideoTool.Merge;
        var merger = audioMerge ? audio as IMediaMerger : video as IMediaMerger;
        if (merger is null || audioMerge == videoMerge || order.Count is < 2 or > VideoTools.MaxMergeClips
            || order.Distinct().Count() != order.Count || !order.Order().SequenceEqual(choice.Item.FileIndexes.Order())
            || order.Any(i => i < 0 || i >= files.Count || (audioMerge ? files[i].Audio is not { HasVideo: false } : files[i].Video is null)))
        {
            throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
        }

        if (location == OutputLocation.ChosenFolder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(outputFolder);
        }

        var sources = new List<FileStream>();
        var results = choice.Item.Skipped.Select(s => new FileResult(s.Index, FileOutcome.Skipped, MediaSkip: s.Reason)).ToList();
        try
        {
            foreach (var i in order)
            {
                cancellationToken.ThrowIfCancellationRequested();
                sources.Add(SourceFile.OpenRead(files[i].Path));
            }

            var first = files[order[0]].Path;
            var folder = location == OutputLocation.ChosenFolder ? outputFolder! : Path.GetDirectoryName(Path.GetFullPath(first))!;
            using var output = outputs.Create(folder);
            await merger.MergeAsync(sources, output, new MergeProgress(progress, order.Count), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var length = output.Stream.Length;
            var created = output.Commit(audioMerge
                ? OutputNamer.Candidates(first, folder, AudioFormat.Flac, ToolNaming.Suffix(AudioTool.Merge))
                : OutputNamer.Candidates(first, folder, VideoFormat.Mp4, ToolNaming.Suffix(VideoTool.Merge)));
            results.Add(new FileResult(order[0], FileOutcome.Succeeded, created, OutputLength: length, OutputWrittenUtc: File.GetLastWriteTimeUtc(created)));
            results.AddRange(order.Skip(1).Select(i => new FileResult(i, FileOutcome.Succeeded)));
            progress.Report(new BatchProgress(order.Count + 1, order.Count + 1));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            results.AddRange(order.Select(i => new FileResult(i, FileOutcome.Cancelled)));
        }
        catch (ConversionException ex)
        {
            results.AddRange(order.Select(i => new FileResult(i, FileOutcome.Failed, Error: ex.Code)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            results.AddRange(order.Select(i => new FileResult(i, FileOutcome.Failed, Error: ConversionErrorCode.CannotWriteOutput)));
        }
        finally
        {
            foreach (var source in sources)
            {
                await source.DisposeAsync().ConfigureAwait(false);
            }
        }

        return new BatchSummary([.. results.OrderBy(r => r.Index)]);
    }

    private sealed class MergeProgress(IProgress<BatchProgress> progress, int count) : IProgress<int>
    {
        public void Report(int value) => progress.Report(new BatchProgress(value, count + 1));
    }

    private Task<BatchSummary> RunBatchAsync(IReadOnlyList<int> indexes, IReadOnlyList<SkippedFile> exclusions,
        IReadOnlyList<SelectedFile> files, OutputLocation location, string? outputFolder, IProgress<BatchProgress> progress,
        CancellationToken cancellationToken, WheelItem? item, VideoEdit? edit, AudioEdit? audioEdit = null)
    {
        if (location == OutputLocation.ChosenFolder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(outputFolder);
        }

        var selected = indexes.ToHashSet();
        var skipped = exclusions.ToDictionary(s => s.Index, s => s.Reason);
        return BatchPipeline.RunFilesAsync([.. files.Select(f => f.Path)], maxParallel, progress, cancellationToken, ConvertAsync);

        async Task<FileResult> ConvertAsync(int index, string path, CancellationToken ct)
        {
            if (!selected.Contains(index))
            {
                return new FileResult(index, FileOutcome.Skipped, MediaSkip: skipped[index]);
            }

            try
            {
                var folder = location == OutputLocation.ChosenFolder ? outputFolder! : Path.GetDirectoryName(Path.GetFullPath(path))!;
                await using var input = SourceFile.OpenRead(path);
                using var output = outputs.Create(folder);
                var stages = new Progress<ConversionProgress>();
                IEnumerable<string> candidates;
                if (audioEdit is not null)
                {
                    var outcome = await ((IAudioEditor)audio).EditAsync(input, output, audioEdit, stages, ct).ConfigureAwait(false);
                    if (outcome.Skipped is { } reason)
                    {
                        return new FileResult(index, FileOutcome.Skipped, ToolSkip: reason);
                    }

                    candidates = OutputNamer.Candidates(path, folder, audioEdit.Output, ToolNaming.Suffix(audioEdit.Tool));
                }
                else if (edit is not null)
                {
                    var outcome = await ((IVideoEditor)video).EditAsync(input, output, edit, stages, ct).ConfigureAwait(false);
                    if (outcome.Skipped is { } reason)
                    {
                        return new FileResult(index, FileOutcome.Skipped, ToolSkip: reason);
                    }

                    var suffix = ToolNaming.Suffix(edit.Tool);
                    candidates = edit.IsFrame
                        ? OutputNamer.Candidates(path, folder, ImageFormat.Png, suffix, [path])
                        : OutputNamer.Candidates(path, folder, VideoFormat.Mp4, suffix);
                }
                else if (item!.VideoTarget is { } movie)
                {
                    await video.ConvertAsync(new VideoRequest(input, movie, output), stages, ct).ConfigureAwait(false);
                    candidates = OutputNamer.Candidates(path, folder, movie);
                }
                else
                {
                    var sound = item.AudioTarget!.Value;
                    await audio.ConvertAsync(new AudioRequest(input, sound, output), stages, ct).ConfigureAwait(false);
                    candidates = OutputNamer.Candidates(path, folder, sound);
                }

                ct.ThrowIfCancellationRequested();
                var length = output.Stream.Length;
                var created = output.Commit(candidates);
                return new FileResult(index, FileOutcome.Succeeded, created, OutputLength: length, OutputWrittenUtc: File.GetLastWriteTimeUtc(created));
            }
            catch (ConversionException ex)
            {
                var outcome = ex.Code switch
                {
                    ConversionErrorCode.Cancelled => FileOutcome.Cancelled,
                    ConversionErrorCode.AllowanceExhausted => FileOutcome.Skipped,
                    _ => FileOutcome.Failed,
                };
                return new FileResult(index, outcome, Error: ex.Code);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new FileResult(index, FileOutcome.Failed, Error: ConversionErrorCode.CannotWriteOutput);
            }
        }
    }
}
