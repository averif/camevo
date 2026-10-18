using System.Threading.Channels;
using System.Windows;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Interaction;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace WheelConvt.Native.Tests;

/// <summary>Slice 8: CF_HDROP reading, the OLE drop target's read-once and Copy-only rules, hook life
/// cycle and monitor queries. Real drags are manual checks (docs/PHASE1_MANUAL_CHECKS.md).</summary>
public class FileDropReaderTests
{
    [Fact]
    public void Reads_all_paths_from_a_real_ole_data_object()
    {
        string[] paths = [@"C:\photos\a.jpg", @"C:\photos\b c.png", @"D:\x\ü.heic"];
        var data = new DataObject(DataFormats.FileDrop, paths);
        var payload = FileDropReader.Read(data);
        Assert.Null(payload.ReadError);
        Assert.Equal(paths, payload.Files);
    }

    [Fact]
    public void Web_style_drag_without_file_drop_reports_the_error_and_no_files()
    {
        var data = new DataObject(DataFormats.UnicodeText, "https://example.com/cat.jpg");
        var payload = FileDropReader.Read(data);
        Assert.False(payload.HasFiles);
        Assert.NotNull(payload.ReadError);
    }
}

public class OleDropTargetTests
{
    private sealed class Sink(Func<int, int, DropFeedback> over) : IDropSink
    {
        public List<DragPayload> Entered { get; } = [];

        public List<DragPayload> Dropped { get; } = [];

        public DropFeedback OnEnter(DragPayload payload, int x, int y)
        {
            Entered.Add(payload);
            return over(x, y);
        }

        public DropFeedback OnOver(int x, int y) => over(x, y);

        public void OnLeave()
        {
        }

        public void OnDrop(DragPayload payload, int x, int y) => Dropped.Add(payload);
    }

    private const int Copy = 1;
    private const int Move = 2;
    private const int Link = 4;

    private static (OleDropTarget Target, Func<int> Reads) Create(IDropSink sink)
    {
        var reads = 0;
        var target = new OleDropTarget(sink, 0, data =>
        {
            reads++;
            return FileDropReader.Read(data);
        }, useDragImageHelper: false);
        return (target, () => reads);
    }

    private static ComTypes.IDataObject Files(params string[] paths) => new DataObject(DataFormats.FileDrop, paths);

    [Fact]
    public void Data_is_read_once_per_session_even_across_many_enters_and_moves()
    {
        var sink = new Sink((_, _) => DropFeedback.Copy);
        var (target, reads) = Create(sink);
        var data = Files(@"C:\a.png");
        target.BeginSession();
        for (var i = 0; i < 40; i++)
        {
            var e = Copy | Move | Link;
            target.DragEnter(data, 0, new PointL { X = i, Y = i }, ref e);
            e = Copy | Move | Link;
            target.DragOver(0, new PointL { X = i, Y = i }, ref e);
            target.DragLeave();
        }

        var effect = Copy;
        target.Drop(data, 0, default, ref effect);
        Assert.Equal(1, reads());
        Assert.Single(sink.Dropped);
    }

    [Fact]
    public void A_failed_read_is_cached_too()
    {
        var (target, reads) = Create(new Sink((_, _) => DropFeedback.None));
        var web = (ComTypes.IDataObject)new DataObject(DataFormats.UnicodeText, "x");
        target.BeginSession();
        for (var i = 0; i < 10; i++)
        {
            var e = Copy;
            target.DragEnter(web, 0, default, ref e);
            Assert.Equal(0, e);
        }

        Assert.Equal(1, reads());
    }

    [Fact]
    public void New_session_reads_again()
    {
        var (target, reads) = Create(new Sink((_, _) => DropFeedback.Copy));
        var e = Copy;
        target.BeginSession();
        target.DragEnter(Files(@"C:\a.png"), 0, default, ref e);
        target.BeginSession();
        e = Copy;
        target.DragEnter(Files(@"C:\b.png"), 0, default, ref e);
        Assert.Equal(2, reads());
    }

    [Theory]
    [InlineData(Copy | Move | Link, Copy)]
    [InlineData(Move, 0)]              // source only allows Move: we answer None, never Move
    [InlineData(Copy | Link, Copy)]
    [InlineData(Link, 0)]
    public void Only_ever_answers_copy_never_move(int allowed, int expected)
    {
        var (target, _) = Create(new Sink((_, _) => DropFeedback.Copy));
        target.BeginSession();
        var e = allowed;
        target.DragEnter(Files(@"C:\a.png"), 0, default, ref e);
        Assert.Equal(expected, e);
        e = allowed;
        target.DragOver(0, default, ref e);
        Assert.Equal(expected, e);
        e = allowed;
        target.Drop(Files(@"C:\a.png"), 0, default, ref e);
        Assert.Equal(expected, e);
    }

    [Fact]
    public void Hub_or_outside_answers_none()
    {
        var (target, _) = Create(new Sink((x, _) => x > 100 ? DropFeedback.Copy : DropFeedback.None));
        target.BeginSession();
        var e = Copy;
        target.DragEnter(Files(@"C:\a.png"), 0, new PointL { X = 10 }, ref e);
        Assert.Equal(0, e);
        e = Copy;
        target.DragOver(0, new PointL { X = 150 }, ref e);
        Assert.Equal(Copy, e);
    }

    [Fact]
    public void A_throwing_sink_never_breaks_the_drag()
    {
        var failures = 0;
        var target = new OleDropTarget(new Sink((_, _) => throw new InvalidOperationException("ui bug")), 0, useDragImageHelper: false);
        target.SinkFailed += (_, _) => failures++;
        target.BeginSession();
        var e = Copy;
        Assert.Equal(0, target.DragEnter(Files(@"C:\a.png"), 0, default, ref e));
        Assert.Equal(0, e);
        e = Copy;
        Assert.Equal(0, target.Drop(Files(@"C:\a.png"), 0, default, ref e));
        Assert.Equal(0, e);
        Assert.True(failures >= 2);
    }

    [Fact]
    public void Shell_drag_image_helper_can_be_created()
    {
        // Creates CLSID_DragDropHelper and casts to IDropTargetHelper (proves the GUIDs are right).
        // The helper is an STA object; the app creates it on WPF's STA UI thread, so do the same here.
        object? helper = null;
        var thread = new Thread(() =>
        {
            var target = new OleDropTarget(new Sink((_, _) => DropFeedback.None), 0, useDragImageHelper: true);
            var field = typeof(OleDropTarget).GetField("_helper", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            helper = field.GetValue(target);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.NotNull(helper);
    }
}

public class HookAndScreenTests
{
    [Fact]
    public void Hook_installs_and_removes_cleanly_and_only_once_per_process()
    {
        var channel = Channel.CreateUnbounded<InputEvent>();
        using (var hook = new LowLevelInputHook(channel.Writer))
        {
            Assert.Equal(0, hook.CallbackErrors);
            Assert.Throws<InvalidOperationException>(() => new LowLevelInputHook(channel.Writer));
        }

        // After dispose a new hook can be installed again (the old one is gone).
        using var again = new LowLevelInputHook(channel.Writer);
        again.Dispose();
        again.Dispose(); // idempotent
    }

    [Fact]
    public void Work_area_of_the_primary_monitor_contains_its_origin_and_scale_is_sane()
    {
        var screen = new Screen();
        var area = screen.WorkAreaAt(new PixelPoint(10, 10));
        Assert.True(area.Width > 200 && area.Height > 200);
        Assert.InRange(screen.ScaleAt(new PixelPoint(10, 10)), 1.0, 5.0);
        var (x, y) = screen.DragThreshold;
        Assert.InRange(x, 1, 100);
        Assert.InRange(y, 1, 100);
    }
}
