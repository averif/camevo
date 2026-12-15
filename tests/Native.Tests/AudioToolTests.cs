using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Files;
using WheelConvt.Native.Sandbox;
using static WheelConvt.Native.Tests.AudioEngineTests;

namespace WheelConvt.Native.Tests;

[Trait("Category", "LocalFixtures")]
public class AudioToolTests
{
    private static string Tone(TempDir folder, string name, int rate, int seconds, int amplitude)
    {
        var path = Path.Combine(folder.Path, name);
        using var writer = new BinaryWriter(File.Create(path));
        var samples = rate * seconds;
        writer.Write("RIFF"u8);
        writer.Write(36 + samples * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(samples * 2);
        for (var i = 0; i < samples; i++)
        {
            writer.Write((short)(amplitude * Math.Sin(2 * Math.PI * 440 * i / rate)));
        }

        return path;
    }

    private static async Task<int> PeakAsync(SandboxedAudioConverter engine, string path)
    {
        var wave = await engine.ConvertFileAsync(path, AudioFormat.Wav, new Progress<ConversionProgress>(), CancellationToken.None);
        var bytes = File.ReadAllBytes(wave);
        int start = bytes.AsSpan().IndexOf("data"u8);
        Assert.True(start > 0);
        var peak = 0;
        for (int i = start + 8; i < start + 8008; i += 2)
        {
            peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(bytes, i)));
        }

        return peak;
    }

    private static ToolChoice Choice(IReadOnlyList<SelectedFile> files, AudioTool tool, AudioPreset preset)
    {
        var model = ToolWheelModel.Build(files, ToolCatalog.Build([]));
        var item = Assert.Single(model.Items, i => i.Audio?.Tool == tool);
        return new ToolChoice(item, null, Sound: new AudioEdit(tool, preset));
    }

    [LocalAudioFact]
    public async Task Trim_normalize_and_compress_write_verified_copies_and_skip_larger_results()
    {
        using var folder = new TempDir();
        using var target = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var engine = tools.Converter;
        var pipeline = new MediaBatchPipeline(engine, tools.CreateVideoConverter(AlwaysAllowGate.Instance), new SafeOutputFileFactory(), 2);
        var input = Tone(folder, "quiet.wav", 44100, 16, 500);
        var original = File.ReadAllBytes(input);
        async Task<BatchSummary> Run(string path, AudioTool tool, AudioPreset preset)
        {
            var files = await SelectionInspector.InspectAsync([path], CancellationToken.None, engine.Probe.ProbeAsync);
            return await pipeline.EditAsync(Choice(files, tool, preset), files, OutputLocation.ChosenFolder, target.Path,
                new Progress<BatchProgress>(), CancellationToken.None);
        }

        var trim = Assert.Single((await Run(input, AudioTool.Trim, AudioPreset.First15)).Created).OutputPath!;
        Assert.Equal("quiet (trimmed).flac", Path.GetFileName(trim));
        using var file = SourceFile.OpenRead(trim);
        var info = await engine.Probe.ProbeAsync(file, CancellationToken.None);
        Assert.InRange(info.DurationSeconds ?? 0, 14.99, 15.01);
        Assert.Equal("flac", Assert.Single(info.Streams).Codec);
        var normal = Assert.Single((await Run(input, AudioTool.Normalize, AudioPreset.Lufs16)).Created).OutputPath!;
        Assert.True(await PeakAsync(engine, normal) > 1500);
        var low = Assert.Single((await Run(input, AudioTool.Compress, AudioPreset.Kbps64)).Created).OutputPath!;
        var high = Assert.Single((await Run(input, AudioTool.Compress, AudioPreset.Kbps128)).Created).OutputPath!;
        Assert.Equal(".mp3", Path.GetExtension(low));
        Assert.True(new FileInfo(high).Length > new FileInfo(low).Length * 1.9);
        var skipped = await Run(low, AudioTool.Compress, AudioPreset.Kbps128);
        Assert.Equal(1, skipped.Skipped);
        Assert.Empty(skipped.Created);
        Assert.Equal(original, File.ReadAllBytes(input));

        using var cancel = new CancellationTokenSource();
        using var source = SourceFile.OpenRead(input);
        using var output = SafeOutputFile.Create(target.Path);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.EditAsync(source, output,
            new AudioEdit(AudioTool.Normalize, AudioPreset.Lufs14), new CancelOnEncode(cancel), cancel.Token));
    }

    [LocalAudioFact]
    public async Task Ordered_merge_resamples_tracks_and_only_offers_the_new_file_to_undo()
    {
        using var folder = new TempDir();
        using var target = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var engine = tools.Converter;
        var pipeline = new MediaBatchPipeline(engine, tools.CreateVideoConverter(AlwaysAllowGate.Instance), new SafeOutputFileFactory(), 2);
        var a = Tone(folder, "quiet.wav", 44100, 2, 100);
        var b = Tone(folder, "loud.wav", 32000, 1, 9000);
        var files = await SelectionInspector.InspectAsync([a, b], CancellationToken.None, engine.Probe.ProbeAsync);
        var choice = Choice(files, AudioTool.Merge, AudioPreset.Order);
        Task<BatchSummary> Run(int[] order, CancellationToken token = default) =>
            pipeline.MergeAsync(choice, files, order, OutputLocation.ChosenFolder, target.Path, new Progress<BatchProgress>(), token);

        await Assert.ThrowsAsync<ConversionException>(() => Run([0, 0]));
        Assert.Equal(2, (await Run([0, 1], new CancellationToken(true))).Cancelled);
        Assert.Empty(target.AllFiles());
        var batch = await Run([1, 0]);
        Assert.Equal(2, batch.Succeeded);
        var path = Assert.Single(batch.Created).OutputPath!;
        Assert.Equal("loud (merged).flac", Path.GetFileName(path));
        using (var file = SourceFile.OpenRead(path))
        {
            var info = await engine.Probe.ProbeAsync(file, CancellationToken.None);
            Assert.InRange(info.DurationSeconds ?? 0, 2.99, 3.01);
            Assert.Equal("flac", Assert.Single(info.Streams).Codec);
        }

        Assert.True(await PeakAsync(engine, path) > 4000);
        Assert.Equal(new UndoResult(path, UndoOutcome.Recycled), Assert.Single(Undo.Run(batch, new TestBin(path))));
    }

    private sealed class TestBin(string expected) : IRecycleBin
    {
        public bool IsAvailableFor(string path) => true;
        public bool TryRecycle(string path) => path == expected;
    }
}
