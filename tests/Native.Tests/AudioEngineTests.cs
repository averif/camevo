using System.Buffers.Binary;
using System.Security.Cryptography;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Files;
using WheelConvt.Native.Sandbox;
using static WheelConvt.Native.Tests.MediaProbeTests;

namespace WheelConvt.Native.Tests;

[Trait("Category", "LocalFixtures")]
public class AudioEngineTests
{
    internal sealed class LocalAudioFactAttribute : LocalProbeFactAttribute
    {
        public LocalAudioFactAttribute()
        {
            if (Skip is null && !File.Exists(Path.Combine(DirectoryPath, "ffmpeg.exe")))
            {
                Skip = "Extract the pinned ffmpeg.exe alongside ffprobe.exe (docs/RUNBOOK.md).";
            }
        }
    }

    internal static string DirectoryPath => Environment.GetEnvironmentVariable("WHEELCONVT_PROBE_DIR")!;

    private static string VerifiedBinary(string name, string expected)
    {
        var path = Path.Combine(DirectoryPath, name);
        using var binary = File.OpenRead(path);
        Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(binary)));
        return path;
    }

    private static string Encoder => VerifiedBinary("ffmpeg.exe", "61A0111A02BC5F33E3168098B0CBD96DFFC9C612D928F4D81496C0C78983EE10");

    private static SandboxedMediaProbe Probe()
    {
        VerifiedBinary("ffprobe.exe", "15BEC270232D737853F3C87667649FA744E7EA6E540F9F7809DBAB6F9264254E");
        return new SandboxedMediaProbe(DirectoryPath);
    }

    private static SandboxedAudioConverter Engine()
    {
        _ = Encoder;
        _ = Probe();
        return new SandboxedAudioConverter(DirectoryPath, AlwaysAllowGate.Instance);
    }

    private static Task<string> ConvertAsync(SandboxedAudioConverter engine, string path, AudioFormat target) =>
        engine.ConvertFileAsync(path, target, new Progress<ConversionProgress>(), CancellationToken.None);

    [LocalAudioFact]
    public async Task Encodes_every_output_and_reads_it_back_with_the_expected_codec()
    {
        using var folder = new TempDir();
        var engine = Engine();
        var probe = Probe();
        var input = Path.Combine(folder.Path, "a photo & 100%.jpg");
        var wave = Wave();
        File.WriteAllBytes(input, wave);
        var timestamp = File.GetLastWriteTimeUtc(input);
        var flac = await ConvertAsync(engine, input, AudioFormat.Flac);
        Assert.Equal("flac", await CodecAsync(flac));
        foreach (var (target, codec) in new Dictionary<AudioFormat, string>
        {
            [AudioFormat.Wav] = "pcm_s16le",
            [AudioFormat.Aiff] = "pcm_s16be",
            [AudioFormat.Opus] = "opus",
            [AudioFormat.Ogg] = "vorbis",
            [AudioFormat.M4A] = "aac",
            [AudioFormat.Mp3] = "mp3",
        })
        {
            var path = await ConvertAsync(engine, flac, target);
            Assert.Equal(codec, await CodecAsync(path));
            Assert.Equal("flac", await CodecAsync(await ConvertAsync(engine, path, AudioFormat.Flac)));
        }

        Assert.Equal(wave, File.ReadAllBytes(input));
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(input));
        Assert.Equal(14, folder.AllFiles().Length);

        async Task<string> CodecAsync(string path)
        {
            using var file = SourceFile.OpenRead(path);
            var result = await probe.ProbeAsync(file, CancellationToken.None);
            Assert.True(result.HasAudio);
            return Assert.Single(result.Streams).Codec;
        }
    }

    [LocalAudioFact]
    public async Task Wma_input_silent_video_corruption_and_cancellation()
    {
        using var folder = new TempDir();
        var engine = Engine();
        var wma = await FixtureAsync(folder, "asf");
        var converted = await ConvertAsync(engine, wma, AudioFormat.Wav);
        Assert.True(File.Exists(converted));
        var silent = await FixtureAsync(folder, "mp4", silent: true);
        var damaged = Path.Combine(folder.Path, "damaged.mp4");
        File.WriteAllBytes(damaged, [.. Wave().Take(20)]);
        var before = folder.AllFiles();
        var error = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(engine, silent, AudioFormat.Mp3));
        Assert.Equal(ConversionErrorCode.UnsupportedFormat, error.Code);
        await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(engine, damaged, AudioFormat.Mp3));
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            engine.ConvertFileAsync(wma, AudioFormat.Flac, new Progress<ConversionProgress>(), cancel.Token));
        Assert.Equal(before, folder.AllFiles());
    }

    // Generate only from synthetic audio and a built-in colour source. No external paths reach ffmpeg.
    internal static async Task<string> FixtureAsync(TempDir folder, string format, bool silent = false, bool wmv = false, bool longClip = false)
    {
        var input = Path.Combine(folder.Path, "tone.wav");
        File.WriteAllBytes(input, Wave());
        string[] tracks = format == "asf" && !wmv
            ? ["-c:a", "wmav2", "-ar", "44100"]
            : ["-f", "lavfi", "-i", longClip ? "testsrc2=size=160x120:duration=7" : "testsrc2=size=64x48:duration=1", "-c:v", wmv ? "wmv2" : "mpeg4",
                .. (silent ? new[] { "-an" } : new[] { "-c:a", wmv ? "wmav2" : "aac", "-ar", "44100" })];
        return await GenerateAsync(folder, input, "sample." + format, ["-i", "fd:", .. tracks, "-f", format]);
    }

    internal static async Task<string> GenerateAsync(TempDir folder, string input, string name, string[] options)
    {
        using var source = SourceFile.OpenRead(input);
        using var output = SafeOutputFile.Create(folder.Path);
        var container = AppContainerProfile.CreateOrOpen("WheelConvt.MediaProbe");
        container.GrantReadExecute(DirectoryPath);
        string[] arguments = ["-nostdin", "-v", "quiet", .. options, "fd:"];
        using var process = SandboxedProcess.StartMedia(container, Encoder, arguments, SandboxLimits.Default, source,
            ((FileStream)output.Stream).SafeFileHandle);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (!process.HasExited)
        {
            await Task.Delay(20, timeout.Token);
        }

        Assert.Equal(0u, process.ExitCode);
        return output.Commit([Path.Combine(folder.Path, name)]);
    }

    [LocalAudioFact]
    public async Task Reads_trailing_movie_index_beyond_prefix_without_changing_source()
    {
        var probe = Probe();
        foreach (var format in new[] { "mp4", "mov" })
        {
            using var folder = new TempDir();
            var path = await FixtureAsync(folder, format);
            var bytes = File.ReadAllBytes(path);
            var moov = bytes.AsSpan().LastIndexOf("moov"u8) - 4;
            Assert.True(moov > bytes.AsSpan().IndexOf("mdat"u8));
            // Insert a sparse free box just before the index. Existing media offsets remain valid.
            using (var file = File.OpenWrite(path))
            {
                file.Position = moov;
                var free = new byte[8];
                BinaryPrimitives.WriteUInt32BigEndian(free, SandboxedMediaProbe.MaxInputBytes + 4096);
                "free"u8.CopyTo(free.AsSpan(4));
                file.Write(free);
                file.Position = moov + SandboxedMediaProbe.MaxInputBytes + 4096;
                file.Write(bytes.AsSpan(moov));
            }

            using var source = SourceFile.OpenRead(path);
            var timestamp = File.GetLastWriteTimeUtc(path);
            var hash = SHA256.HashData(source);
            source.Position = 17;
            var media = await probe.ProbeAsync(source, CancellationToken.None);
            Assert.True(media.HasAudio && media.HasVideo);
            Assert.Equal(64, media.Streams.Single(s => s.Kind == MediaStreamKind.Video).Width);
            Assert.Equal(17, source.Position);
            source.Position = 0;
            Assert.Equal(hash, SHA256.HashData(source));
            Assert.Equal(timestamp, File.GetLastWriteTimeUtc(path));
            var mp3 = await ConvertAsync(Engine(), path, AudioFormat.Mp3);
            using var extracted = SourceFile.OpenRead(mp3);
            var track = Assert.Single((await probe.ProbeAsync(extracted, CancellationToken.None)).Streams);
            Assert.Equal("mp3", track.Codec);
        }
    }

    [Fact]
    public void Rejects_unverified_local_tools_before_launch()
    {
        using var folder = new TempDir();
        File.WriteAllText(Path.Combine(folder.Path, "ffprobe.exe"), "fake");
        File.WriteAllText(Path.Combine(folder.Path, "ffmpeg.exe"), "fake");
        if (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64)
        {
            Assert.Throws<InvalidDataException>(() => LocalAudioTools.Open(folder.Path));
        }
        else
        {
            Assert.Throws<NotSupportedException>(() => LocalAudioTools.Open(folder.Path));
        }
    }

    [LocalAudioFact]
    public async Task Wheel_inspection_and_batch_recheck_inputs_and_respect_the_output_folder()
    {
        using var folder = new TempDir();
        using var destination = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var wave = Path.Combine(folder.Path, "song.jpg");
        var movie = await FixtureAsync(folder, "mov");
        var removed = Path.Combine(folder.Path, "removed.wav");
        var silent = await FixtureAsync(folder, "mp4", silent: true);
        File.WriteAllBytes(wave, Wave());
        File.WriteAllBytes(removed, Wave());
        string[] paths = [wave, movie, removed, silent];
        var matrix = CapabilityMatrix.Build([]);
        var disabled = await SelectionInspector.InspectAsync(paths, CancellationToken.None);
        Assert.Empty(WheelModel.Build(disabled, matrix).Items);
        var files = await SelectionInspector.InspectAsync(paths, CancellationToken.None, tools.Converter.Probe.ProbeAsync);
        var item = Assert.Single(WheelModel.Build(files, matrix).Items);
        Assert.Equal(AudioFormat.Mp3, item.AudioTarget);
        Assert.Equal([0, 1, 2], item.FileIndexes);
        Assert.True(files[3].AudioUnavailable);
        File.WriteAllText(removed, "changed");
        var pipeline = new MediaBatchPipeline(tools.Converter, tools.CreateVideoConverter(AlwaysAllowGate.Instance), new SafeOutputFileFactory(), 2);
        var summary = await pipeline.RunAsync(item, files, OutputLocation.ChosenFolder, destination.Path,
            new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(2, summary.Succeeded);
        Assert.Equal(1, summary.Skipped);
        Assert.Equal(SkipReason.NoAudioTrack, summary.Files[3].MediaSkip);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(ConversionErrorCode.UnsupportedFormat, summary.Files[2].Error);
        Assert.Equal(2, destination.AllFiles().Length);
        Assert.All(summary.Created, result =>
        {
            Assert.Equal(destination.Path, Path.GetDirectoryName(result.OutputPath));
            Assert.Equal(".mp3", Path.GetExtension(result.OutputPath));
            Assert.Equal(new FileInfo(result.OutputPath!).Length, result.OutputLength);
            Assert.Equal(File.GetLastWriteTimeUtc(result.OutputPath!), result.OutputWrittenUtc);
        });

        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var cancelled = await pipeline.RunAsync(item, files, OutputLocation.ChosenFolder, destination.Path,
            new Progress<BatchProgress>(), cancel.Token);
        Assert.Equal(files.Count, cancelled.Cancelled);
        Assert.Equal(2, destination.AllFiles().Length);
    }

    internal sealed class CancelOnEncode(CancellationTokenSource cancel) : IProgress<ConversionProgress>
    {
        public void Report(ConversionProgress value)
        {
            if (value.Stage == ConversionStage.Encoding)
            {
                cancel.Cancel();
            }
        }
    }

    [LocalAudioFact]
    public async Task Concurrent_writes_claim_separate_names_and_cancellation_discards_the_temp_file()
    {
        using var folder = new TempDir();
        var engine = Engine();
        var input = Path.Combine(folder.Path, "sample.wav");
        var existing = Path.Combine(folder.Path, "sample.mp3");
        File.WriteAllBytes(input, Wave());
        File.WriteAllText(existing, "keep");
        var results = await Task.WhenAll(ConvertAsync(engine, input, AudioFormat.Mp3), ConvertAsync(engine, input, AudioFormat.Mp3));
        Assert.Equal(["sample (1).mp3", "sample (2).mp3"], results.Select(Path.GetFileName).Order().ToArray());
        Assert.Equal("keep", File.ReadAllText(existing));
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            engine.ConvertFileAsync(input, AudioFormat.Flac, new CancelOnEncode(cancel), cancel.Token));
        Assert.Equal(4, folder.AllFiles().Length);
        Assert.Equal(Wave(), File.ReadAllBytes(input));
    }
}
