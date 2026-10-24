using WheelConvt.Core.Conversion;

namespace WheelConvt.Core.Worker;

/// <summary>
/// Worker side of a tool job's inputs: each input arrives as its own run of Data frames ending in End,
/// one after another on the same pipe. The streams must be read in order (reading a later input first
/// skips the earlier ones; going back is a programming error), the total is capped, and
/// <see cref="DrainAllAsync"/> consumes whatever is left so the next job starts in sync.
/// </summary>
public sealed class SequencedInputs
{
    private readonly Stream _source;
    private readonly long _maxTotalBytes;
    private readonly Input[] _inputs;
    private int _current;
    private long _total;

    public SequencedInputs(Stream source, int count, long maxTotalBytes)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        _source = source;
        _maxTotalBytes = maxTotalBytes;
        _inputs = [.. Enumerable.Range(0, count).Select(i => new Input(this, i))];
    }

    public IReadOnlyList<Stream> Streams => _inputs;

    /// <summary>Reads every remaining input up to its End frame.</summary>
    public async Task DrainAllAsync(CancellationToken ct)
    {
        for (var i = _current; i < _inputs.Length; i++)
        {
            await _inputs[i].Frames.DrainAsync(ct).ConfigureAwait(false);
            _current = i;
        }
    }

    private async Task MoveToAsync(int index, CancellationToken ct)
    {
        if (index < _current)
        {
            throw new InvalidOperationException("Tool inputs must be read in order.");
        }

        for (; _current < index; _current++)
        {
            await _inputs[_current].Frames.DrainAsync(ct).ConfigureAwait(false);
        }
    }

    private void Count(int bytes)
    {
        _total += bytes;
        if (_total > _maxTotalBytes)
        {
            throw new ConversionException(ConversionErrorCode.TooLarge);
        }
    }

    private sealed class Input(SequencedInputs owner, int index) : Stream
    {
        public FrameInputStream Frames { get; } = new(owner._source);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await owner.MoveToAsync(index, cancellationToken).ConfigureAwait(false);
            var n = await Frames.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            owner.Count(n);
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
