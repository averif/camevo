using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Engines.Images.Tests;

internal static class Engine
{
    public static readonly ImageConverter Converter = new();

    public static async Task<(byte[] Output, ConversionOutcome Outcome)> ConvertAsync(byte[] input, ImageFormat from, ImageFormat to, ConversionOptions? options = null)
    {
        // Forward-only streams, like the worker's pipes: the engine must never seek or read Position.
        using var source = new ForwardOnlyStream(new MemoryStream(input, writable: false));
        using var buffer = new MemoryStream();
        using var output = new ForwardOnlyStream(buffer);
        var outcome = await Converter.ConvertAsync(
            new ConversionRequest(source, from, to, options ?? ConversionOptions.Default, output),
            new Progress<ConversionProgress>(),
            CancellationToken.None);
        return (buffer.ToArray(), outcome);
    }

    public static async Task<ConversionErrorCode> FailureAsync(byte[] input, ImageFormat from, ImageFormat to, ConversionOptions? options = null)
    {
        var ex = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(input, from, to, options));
        return ex.Code;
    }
}

/// <summary>Wraps a stream and hides seeking, length and position (like an anonymous pipe).</summary>
internal sealed class ForwardOnlyStream(Stream inner) : Stream
{
    public override bool CanRead => inner.CanRead;

    public override bool CanSeek => false;

    public override bool CanWrite => inner.CanWrite;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush() => inner.Flush();

    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
