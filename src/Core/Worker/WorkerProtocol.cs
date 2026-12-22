using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;

namespace WheelConvt.Core.Worker;

public enum FrameType : byte
{
    /// <summary>App → worker: a <see cref="WorkerRequest"/> (JSON). Followed by Data frames and End.</summary>
    Request = 1,

    /// <summary>Either direction: a chunk of file bytes.</summary>
    Data = 2,

    /// <summary>App → worker: end of the input bytes.</summary>
    End = 3,

    /// <summary>Worker → app: a <see cref="WorkerProgress"/> (JSON).</summary>
    Progress = 4,

    /// <summary>Worker → app: success, a <see cref="WorkerResult"/> (JSON). Output Data frames came before it.</summary>
    Result = 5,

    /// <summary>Worker → app: failure, a <see cref="WorkerError"/> (JSON). Any output sent so far is discarded.</summary>
    Error = 6,

    /// <summary>App → worker: a <see cref="WorkerToolRequest"/> (JSON). Followed, for each input in
    /// order, by its Data frames and an End frame (Phase 2, protocol v2).</summary>
    ToolRequest = 7,

    /// <summary>App → worker: a <see cref="WorkerPreviewRequest"/> (JSON), then the image as Data frames
    /// and End. The worker answers with the preview's raw pixels as Data frames, then
    /// <see cref="PreviewResult"/> (or <see cref="Error"/>). T9, crop selector.</summary>
    PreviewRequest = 8,

    /// <summary>Worker → app: a <see cref="WorkerPreviewResult"/> (JSON) after the pixel Data frames.</summary>
    PreviewResult = 9,
    DataRequest = 10,
}

public sealed record WorkerRequest(ImageFormat From, ImageFormat To, ConversionOptions Options);

public sealed record WorkerProgress(ConversionStage Stage, double Fraction);

/// <summary>A tool job: settings, one detected format per input (in order), options.</summary>
/// <summary>Asks for the crop selector's preview of one image.</summary>
public sealed record WorkerPreviewRequest(ImageFormat Format, ConversionOptions Options);

/// <summary>The preview's sizes (the pixels came before it as Data frames). Checked by
/// <see cref="ToPreview"/> before the app uses anything.</summary>
public sealed record WorkerPreviewResult(int Width, int Height, int SourceWidth, int SourceHeight, IReadOnlyList<ConversionNote> Notes)
{
    /// <summary>The preview, or a protocol error if the sizes and the pixels don't agree exactly.</summary>
    public ImagePreview ToPreview(byte[] pixels, ConversionLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var preview = new ImagePreview(Width, Height, SourceWidth, SourceHeight, pixels, [.. (Notes ?? []).Where(Enum.IsDefined).Distinct()]);
        return preview.IsConsistent(limits) ? preview : throw new WorkerProtocolException("Inconsistent preview.");
    }
}

public sealed record WorkerToolRequest(ToolParameters Parameters, IReadOnlyList<ImageFormat> Inputs, ConversionOptions Options);

/// <summary>Success. <see cref="Skipped"/> is set when a tool wrote nothing (then no Data frames came).
/// <see cref="FailedInputs"/> lists inputs a multi-input job left out (Combine).</summary>
public sealed record WorkerResult(IReadOnlyList<ConversionNote> Notes, ToolSkip? Skipped = null, IReadOnlyList<InputFailure>? FailedInputs = null)
{
    /// <summary>
    /// The app's view of a worker's answer. Everything is checked, because the worker may be
    /// compromised: unknown notes are dropped; an unknown skip, a skip together with output, or a
    /// failed-input entry that is out of range, repeated, all of them, or not a per-image reason is a
    /// protocol violation.
    /// </summary>
    public ConversionOutcome ToOutcome(int inputCount, long outputBytes)
    {
        if (Skipped is { } skip && (!Enum.IsDefined(skip) || outputBytes > 0))
        {
            throw new WorkerProtocolException("Skipped result with output, or unknown skip.");
        }

        var failed = FailedInputs ?? [];
        if (failed.Count > 0 && (failed.Count >= inputCount
            || failed.Any(f => f is null || f.Index < 0 || f.Index >= inputCount || !Enum.IsDefined(f.Code) || !InputFailure.IsPerImage(f.Code))
            || failed.Select(f => f.Index).Distinct().Count() != failed.Count))
        {
            throw new WorkerProtocolException("Invalid failed-input list.");
        }

        return new ConversionOutcome([.. (Notes ?? []).Where(Enum.IsDefined).Distinct()], Skipped, failed.Count == 0 ? null : [.. failed.OrderBy(f => f.Index)]);
    }
}

/// <summary>Limits on tool jobs, checked on both sides of the pipe.</summary>
public static class WorkerLimits
{
    /// <summary>Most inputs in one job (Combine, PHASE2_PLAN.md section 6).</summary>
    public const int MaxToolInputs = 500;

    /// <summary>Most input bytes in one job, all inputs together.</summary>
    public const long MaxToolInputBytes = 2L * 1024 * 1024 * 1024;
}

public sealed record WorkerError(ConversionErrorCode Code);

/// <summary>The worker broke the protocol (or is compromised). The app discards it.</summary>
public sealed class WorkerProtocolException(string message) : Exception(message);

/// <summary>
/// Length-prefixed frames over a byte stream: [type:1][length:4, little-endian][payload]. Payloads are
/// capped so a misbehaving (possibly compromised) worker can never make the app allocate much memory.
/// </summary>
public static class Frames
{
    public const int MaxPayload = 1024 * 1024;
    public const int DataChunk = 64 * 1024;

    public static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        MaxDepth = 8,
    };

    public static async Task WriteAsync(Stream stream, FrameType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (payload.Length > MaxPayload)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), "Frame payload too large.");
        }

        var header = new byte[5];
        header[0] = (byte)type;
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(1), payload.Length);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        if (!payload.IsEmpty)
        {
            await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        }
    }

    public static Task WriteJsonAsync<T>(Stream stream, FrameType type, T value, CancellationToken ct) =>
        WriteAsync(stream, type, JsonSerializer.SerializeToUtf8Bytes(value, Json), ct);

    /// <summary>Reads one frame, or returns null at a clean end of stream (between frames).</summary>
    public static async Task<(FrameType Type, byte[] Payload)?> ReadAsync(Stream stream, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var header = new byte[5];
        var got = await stream.ReadAtLeastAsync(header, 5, throwOnEndOfStream: false, ct).ConfigureAwait(false);
        if (got == 0)
        {
            return null;
        }

        if (got < 5)
        {
            throw new WorkerProtocolException("Truncated frame header.");
        }

        var type = (FrameType)header[0];
        if (!Enum.IsDefined(type))
        {
            throw new WorkerProtocolException("Unknown frame type.");
        }

        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(1));
        if (length is < 0 or > MaxPayload)
        {
            throw new WorkerProtocolException("Frame length out of range.");
        }

        var payload = new byte[length];
        if (length > 0 && await stream.ReadAtLeastAsync(payload, length, throwOnEndOfStream: false, ct).ConfigureAwait(false) < length)
        {
            throw new WorkerProtocolException("Truncated frame payload.");
        }

        return (type, payload);
    }

    public static T ReadJson<T>(byte[] payload)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(payload, Json) ?? throw new WorkerProtocolException("Empty message.");
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // NotSupportedException: e.g. tool parameters without (or with an unknown) type name.
            throw new WorkerProtocolException("Malformed message.");
        }
    }
}

/// <summary>Worker side: exposes the Data frames of one request as a read-only stream, ending at End.</summary>
public sealed class FrameInputStream(Stream source) : Stream
{
    private byte[] _current = [];
    private int _offset;
    private bool _ended;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (_offset >= _current.Length)
        {
            if (_ended)
            {
                return 0;
            }

            var frame = await Frames.ReadAsync(source, cancellationToken).ConfigureAwait(false)
                ?? throw new WorkerProtocolException("Input ended without End frame.");
            switch (frame.Type)
            {
                case FrameType.Data:
                    _current = frame.Payload;
                    _offset = 0;
                    break;
                case FrameType.End:
                    _ended = true;
                    break;
                default:
                    throw new WorkerProtocolException("Unexpected frame in input.");
            }
        }

        var n = Math.Min(buffer.Length, _current.Length - _offset);
        _current.AsMemory(_offset, n).CopyTo(buffer);
        _offset += n;
        return n;
    }

    /// <summary>Consumes any unread input up to End, so the next request starts in sync.</summary>
    public async Task DrainAsync(CancellationToken ct)
    {
        var scratch = new byte[Frames.DataChunk];
        while (await ReadAsync(scratch, ct).ConfigureAwait(false) > 0)
        {
        }
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>Writes everything written to it as Data frames of at most <see cref="Frames.DataChunk"/> bytes.</summary>
public sealed class FrameOutputStream(Stream target, object writeLock) : Stream
{
    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            var n = Math.Min(buffer.Length, Frames.DataChunk);
            var chunk = buffer[..n].ToArray();
            lock (writeLock)
            {
                Frames.WriteAsync(target, FrameType.Data, chunk, CancellationToken.None).GetAwaiter().GetResult();
            }

            buffer = buffer[n..];
        }
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        Write(buffer.AsSpan(offset, count));
        return Task.CompletedTask;
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    public override void Flush()
    {
        lock (writeLock)
        {
            target.Flush();
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
