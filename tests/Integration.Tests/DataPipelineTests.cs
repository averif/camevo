using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Files;

namespace WheelConvt.Integration.Tests;

public sealed class DataPipelineTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    public void Dispose() => _root.Delete(true);

    private sealed class TestBin(string folder) : IRecycleBin
    {
        public bool IsAvailableFor(string path) => true;
        public bool TryRecycle(string path)
        {
            File.Move(path, Path.Combine(folder, Path.GetFileName(path)));
            return true;
        }
    }

    private static ToolChoice Choice(IReadOnlyList<SelectedFile> files, DataTool tool) =>
        new(Assert.Single(ToolWheelModel.Build(files, ToolCatalog.Build([])).Items, item => item.Operation == tool), null);

    [Fact]
    public async Task Extract_flattens_duplicates_protects_originals_and_undo_respects_edits()
    {
        using var pool = Workers.Pool();
        var pipeline = new DataBatchPipeline(pool, new SafeOutputFileFactory(), AlwaysAllowGate.Instance, 2);
        var archive = Path.Combine(_root.FullName, "misnamed.png");
        File.WriteAllBytes(archive, DataWorkerTests.MakeZip(("a/item.txt", "one"), ("b/item.txt", "two")));
        var dest = _root.CreateSubdirectory("out").FullName;
        var original = Path.Combine(dest, "item.txt");
        File.WriteAllText(original, "original");
        var files = await SelectionInspector.InspectAsync([archive], CancellationToken.None, dataRunner: pool);
        var result = await pipeline.ToolAsync(Choice(files, DataTool.Extract), files, OutputLocation.ChosenFolder, dest,
            new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(2, result.Succeeded);
        var paths = Directory.GetFiles(dest).Where(p => p != original).ToArray();
        Assert.Equal(["one", "two"], paths.Select(File.ReadAllText).Order().ToArray());
        File.AppendAllText(paths[0], "modified");
        var undo = Undo.Run(result, new TestBin(_root.CreateSubdirectory("bin").FullName));
        Assert.Single(undo, x => x.Outcome == UndoOutcome.Recycled);
        Assert.Single(undo, x => x.Outcome == UndoOutcome.ChangedSinceCreated);
        Assert.Equal("original", File.ReadAllText(original));
        Assert.True(File.Exists(archive));
    }

    [Fact]
    public async Task Mixed_captions_convert_then_revalidate_and_cancel_zip_without_partial_files()
    {
        using var pool = Workers.Pool();
        var pipeline = new DataBatchPipeline(pool, new SafeOutputFileFactory(), AlwaysAllowGate.Instance, 2);
        var a = Path.Combine(_root.FullName, "a.bin");
        var b = Path.Combine(_root.FullName, "b.bin");
        File.WriteAllText(a, "1\n00:00:01,000 --> 00:00:02,000\nHello\n");
        File.WriteAllText(b, "WEBVTT\n\n00:00:01.000 --> 00:00:02.000\nWorld\n");
        var files = await SelectionInspector.InspectAsync([a, b], CancellationToken.None, dataRunner: pool);
        var wheel = WheelModel.Build(files, CapabilityMatrix.Build([]));
        var item = Assert.Single(wheel.Items, i => i.DataTarget == DataFormat.Txt);
        var progress = new Progress<BatchProgress>();
        var converted = await pipeline.ConvertAsync(item, files, OutputLocation.NextToOriginal, null, progress, CancellationToken.None);
        Assert.Equal(2, converted.Succeeded);
        Assert.Equal("Hello", File.ReadAllText(Path.ChangeExtension(a, ".txt")).Trim());
        File.WriteAllText(a, "changed");
        var shifted = await pipeline.ToolAsync(Choice(files, DataTool.Shift), files, OutputLocation.NextToOriginal, null, progress, CancellationToken.None);
        Assert.Equal(1, shifted.Failed);
        Assert.Equal(1, shifted.Succeeded);
        var before = Directory.GetFiles(_root.FullName).Order().ToArray();
        var pack = Choice(files, DataTool.Pack);
        var cancelled = await pipeline.ToolAsync(pack, files, OutputLocation.NextToOriginal, null, progress, new CancellationToken(true));
        Assert.Equal(2, cancelled.Cancelled);
        Assert.Equal(before, Directory.GetFiles(_root.FullName).Order().ToArray());
        var zip = await pipeline.ToolAsync(pack, files, OutputLocation.NextToOriginal, null, progress, CancellationToken.None);
        using var saved = System.IO.Compression.ZipFile.OpenRead(Assert.Single(zip.Created).OutputPath!);
        Assert.Equal(["a.bin", "b.bin"], saved.Entries.Select(e => e.FullName).ToArray());
    }
}
