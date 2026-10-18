using System.Buffers.Binary;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Worker;

namespace WheelConvt.Core.Tests;

public class WorkerProtocolTests
{
    [Fact]
    public async Task Request_round_trips_with_options()
    {
        using var ms = new MemoryStream();
        var options = ConversionOptions.Default with { JpegQuality = 77, RemoveLocation = false, JpegBackground = new RgbColor(1, 2, 3) };
        await Frames.WriteJsonAsync(ms, FrameType.Request, new WorkerRequest(ImageFormat.Png, ImageFormat.Jpeg, options), CancellationToken.None);
        ms.Position = 0;
        var frame = await Frames.ReadAsync(ms, CancellationToken.None);
        Assert.Equal(FrameType.Request, frame!.Value.Type);
        var back = Frames.ReadJson<WorkerRequest>(frame.Value.Payload);
        Assert.Equal(ImageFormat.Png, back.From);
        Assert.Equal(options, back.Options);
    }

    [Fact]
    public async Task Clean_end_of_stream_is_null()
    {
        using var ms = new MemoryStream();
        Assert.Null(await Frames.ReadAsync(ms, CancellationToken.None));
    }

    private static MemoryStream Raw(byte type, int length, int actualPayload)
    {
        var bytes = new byte[5 + actualPayload];
        bytes[0] = type;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(1), length);
        return new MemoryStream(bytes);
    }

    [Fact]
    public async Task Oversized_frame_is_rejected_before_allocating() =>
        await Assert.ThrowsAsync<WorkerProtocolException>(() => Frames.ReadAsync(Raw(2, int.MaxValue, 0), CancellationToken.None));

    [Fact]
    public async Task Negative_length_is_rejected() =>
        await Assert.ThrowsAsync<WorkerProtocolException>(() => Frames.ReadAsync(Raw(2, -1, 0), CancellationToken.None));

    [Fact]
    public async Task Unknown_type_is_rejected() =>
        await Assert.ThrowsAsync<WorkerProtocolException>(() => Frames.ReadAsync(Raw(99, 0, 0), CancellationToken.None));

    [Fact]
    public async Task Truncated_payload_and_header_are_rejected()
    {
        await Assert.ThrowsAsync<WorkerProtocolException>(() => Frames.ReadAsync(Raw(2, 100, 10), CancellationToken.None));
        await Assert.ThrowsAsync<WorkerProtocolException>(() => Frames.ReadAsync(new MemoryStream([2, 0]), CancellationToken.None));
    }

    [Fact]
    public void Malformed_json_is_a_protocol_error() =>
        Assert.Throws<WorkerProtocolException>(() => Frames.ReadJson<WorkerError>("{\"Code\":"u8.ToArray()));

    [Fact]
    public async Task Output_stream_chunks_and_input_stream_reassembles()
    {
        using var pipe = new MemoryStream();
        var data = new byte[200_000];
        new Random(3).NextBytes(data);
        var output = new FrameOutputStream(pipe, new object());
        output.Write(data);
        await Frames.WriteAsync(pipe, FrameType.End, ReadOnlyMemory<byte>.Empty, CancellationToken.None);
        pipe.Position = 0;

        var input = new FrameInputStream(pipe);
        using var copy = new MemoryStream();
        await input.CopyToAsync(copy);
        Assert.Equal(data, copy.ToArray());
    }

    [Fact]
    public async Task Drain_consumes_unread_input()
    {
        using var pipe = new MemoryStream();
        new FrameOutputStream(pipe, new object()).Write(new byte[100_000]);
        await Frames.WriteAsync(pipe, FrameType.End, ReadOnlyMemory<byte>.Empty, CancellationToken.None);
        await Frames.WriteAsync(pipe, FrameType.Request, "{}"u8.ToArray(), CancellationToken.None);
        pipe.Position = 0;

        var input = new FrameInputStream(pipe);
        await input.DrainAsync(CancellationToken.None);
        Assert.Equal(FrameType.Request, (await Frames.ReadAsync(pipe, CancellationToken.None))!.Value.Type);
    }
}
