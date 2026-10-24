using System.Text;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Worker;

namespace WheelConvt.Core.Tests;

/// <summary>Phase 2 T5: worker protocol v2 for tool jobs (PHASE2_PLAN.md section 3).</summary>
public class ProtocolV2Tests
{
    public static TheoryData<ToolParameters> AllParameterKinds() => new()
    {
        CompressParameters.Level(CompressLevel.Smallest),
        CompressParameters.TargetSize(123_456),
        ResizeParameters.Percent(25),
        ResizeParameters.LongEdge(1920),
        ResizeParameters.Exact(800, 600),
        CropParameters.Aspect(16, 9),
        CropParameters.Rectangle(1, 2, 3, 4),
        new RotateFlipParameters(RotateFlip.FlipVertical),
        new StripMetadataParameters(),
        new CombineParameters(PdfPageSize.Letter),
    };

    [Theory]
    [MemberData(nameof(AllParameterKinds))]
    public async Task Tool_requests_round_trip_with_their_exact_parameters(ToolParameters parameters)
    {
        var request = new WorkerToolRequest(parameters, [ImageFormat.Jpeg, ImageFormat.Png], ConversionOptions.Default with { JpegQuality = 77 });
        using var pipe = new MemoryStream();
        await Frames.WriteJsonAsync(pipe, FrameType.ToolRequest, request, CancellationToken.None);
        pipe.Position = 0;
        var frame = await Frames.ReadAsync(pipe, CancellationToken.None);
        Assert.Equal(FrameType.ToolRequest, frame!.Value.Type);
        var back = Frames.ReadJson<WorkerToolRequest>(frame.Value.Payload);
        Assert.Equal(parameters, back.Parameters);
        Assert.Equal(parameters.GetType(), back.Parameters.GetType());
        Assert.Equal([ImageFormat.Jpeg, ImageFormat.Png], back.Inputs);
        Assert.Equal(77, back.Options.JpegQuality);
    }

    [Theory]
    [InlineData("{\"Parameters\":{\"$type\":\"format-disk\",\"X\":1},\"Inputs\":[\"Png\"],\"Options\":{}}")]
    [InlineData("{\"Parameters\":{\"Mode\":\"Percent\",\"Value\":50},\"Inputs\":[\"Png\"],\"Options\":{}}")]
    [InlineData("{\"Parameters\":{\"$type\":\"resize\",\"Mode\":\"Explode\"},\"Inputs\":[\"Png\"],\"Options\":{}}")]
    [InlineData("{\"Parameters\":{\"$type\":\"resize\"},\"Inputs\":[\"Gif\"],\"Options\":{}}")]
    [InlineData("not json")]
    public void Malformed_or_unknown_tool_requests_are_protocol_errors(string json) =>
        Assert.Throws<WorkerProtocolException>(() => Frames.ReadJson<WorkerToolRequest>(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void Results_carry_the_skip_and_old_results_still_read()
    {
        var withSkip = Frames.ReadJson<WorkerResult>(Encoding.UTF8.GetBytes("{\"Notes\":[],\"Skipped\":\"NotSmaller\"}"));
        Assert.Equal(ToolSkip.NotSmaller, withSkip.Skipped);
        var v1 = Frames.ReadJson<WorkerResult>(Encoding.UTF8.GetBytes("{\"Notes\":[\"FirstFrameOnly\"]}"));
        Assert.Null(v1.Skipped);
        Assert.Equal([ConversionNote.FirstFrameOnly], v1.Notes);
    }

    [Fact]
    public void Failed_inputs_come_back_sorted_and_checked()
    {
        var r = new WorkerResult([ConversionNote.FirstFrameOnly], FailedInputs: [new InputFailure(3, ConversionErrorCode.Corrupt), new InputFailure(1, ConversionErrorCode.TooLarge)]);
        var outcome = r.ToOutcome(inputCount: 5, outputBytes: 100);
        Assert.Equal([1, 3], outcome.FailedInputs!.Select(f => f.Index));
        Assert.Null(new WorkerResult([]).ToOutcome(1, 10).FailedInputs);
    }

    public static TheoryData<string, WorkerResult, int, long> BadResults() => new()
    {
        { "index past the inputs", new WorkerResult([], FailedInputs: [new InputFailure(5, ConversionErrorCode.Corrupt)]), 5, 10 },
        { "negative index", new WorkerResult([], FailedInputs: [new InputFailure(-1, ConversionErrorCode.Corrupt)]), 5, 10 },
        { "same input twice", new WorkerResult([], FailedInputs: [new InputFailure(1, ConversionErrorCode.Corrupt), new InputFailure(1, ConversionErrorCode.Truncated)]), 5, 10 },
        { "every input failed but a result came", new WorkerResult([], FailedInputs: [new InputFailure(0, ConversionErrorCode.Corrupt), new InputFailure(1, ConversionErrorCode.Corrupt)]), 2, 10 },
        { "not a per-image reason", new WorkerResult([], FailedInputs: [new InputFailure(0, ConversionErrorCode.OutOfMemory)]), 3, 10 },
        { "unknown reason", new WorkerResult([], FailedInputs: [new InputFailure(0, (ConversionErrorCode)999)]), 3, 10 },
        { "skip with output", new WorkerResult([], ToolSkip.NotSmaller), 1, 10 },
        { "unknown skip", new WorkerResult([], (ToolSkip)99), 1, 0 },
    };

    [Theory]
    [MemberData(nameof(BadResults))]
    public void A_worker_answer_that_cannot_be_true_is_a_protocol_violation(string name, WorkerResult result, int inputs, long outputBytes)
    {
        var ex = Record.Exception(() => result.ToOutcome(inputs, outputBytes));
        Assert.True(ex is WorkerProtocolException, $"{name}: {ex?.GetType().Name ?? "accepted"}");
    }

    private static async Task<MemoryStream> Inputs(params byte[][] inputs)
    {
        var pipe = new MemoryStream();
        foreach (var input in inputs)
        {
            for (var at = 0; at < input.Length; at += 3)
            {
                await Frames.WriteAsync(pipe, FrameType.Data, input.AsMemory(at, Math.Min(3, input.Length - at)), CancellationToken.None);
            }

            await Frames.WriteAsync(pipe, FrameType.End, ReadOnlyMemory<byte>.Empty, CancellationToken.None);
        }

        await Frames.WriteAsync(pipe, FrameType.Request, "next"u8.ToArray(), CancellationToken.None); // the next job
        pipe.Position = 0;
        return pipe;
    }

    private static async Task<byte[]> ReadAll(Stream s)
    {
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms);
        return ms.ToArray();
    }

    [Fact]
    public async Task Inputs_are_read_in_order_and_a_skipped_input_is_drained()
    {
        using var pipe = await Inputs([1, 2, 3, 4, 5], [6, 7], [8, 9, 10, 11]);
        var inputs = new SequencedInputs(pipe, 3, 1000);
        Assert.Equal([6, 7], await ReadAll(inputs.Streams[1])); // input 0 skipped (drained)
        Assert.Equal([8, 9, 10, 11], await ReadAll(inputs.Streams[2]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAll(inputs.Streams[0])); // no going back
        await inputs.DrainAllAsync(CancellationToken.None);
        Assert.Equal(FrameType.Request, (await Frames.ReadAsync(pipe, CancellationToken.None))!.Value.Type); // still in sync
    }

    [Fact]
    public async Task Drain_all_keeps_the_pipe_in_sync_when_nothing_was_read()
    {
        using var pipe = await Inputs([1, 2, 3], [4, 5, 6]);
        var inputs = new SequencedInputs(pipe, 2, 1000);
        Assert.Equal(1, inputs.Streams[0].ReadByte()); // partly read
        await inputs.DrainAllAsync(CancellationToken.None);
        Assert.Equal(FrameType.Request, (await Frames.ReadAsync(pipe, CancellationToken.None))!.Value.Type);
    }

    [Fact]
    public async Task The_total_of_all_inputs_is_capped()
    {
        using var pipe = await Inputs(new byte[60], new byte[60]);
        var inputs = new SequencedInputs(pipe, 2, 100);
        Assert.Equal(60, (await ReadAll(inputs.Streams[0])).Length);
        var ex = await Assert.ThrowsAsync<ConversionException>(() => ReadAll(inputs.Streams[1]));
        Assert.Equal(ConversionErrorCode.TooLarge, ex.Code);
    }

    [Fact]
    public async Task An_unexpected_frame_inside_the_inputs_is_a_protocol_error()
    {
        using var pipe = new MemoryStream();
        await Frames.WriteAsync(pipe, FrameType.Data, new byte[] { 1 }, CancellationToken.None);
        await Frames.WriteAsync(pipe, FrameType.Result, new byte[] { 2 }, CancellationToken.None);
        pipe.Position = 0;
        var inputs = new SequencedInputs(pipe, 1, 1000);
        await Assert.ThrowsAsync<WorkerProtocolException>(() => ReadAll(inputs.Streams[0]));
    }
}
