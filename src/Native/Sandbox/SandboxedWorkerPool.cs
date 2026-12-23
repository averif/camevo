using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Worker;

namespace WheelConvt.Native.Sandbox;

public sealed record WorkerPoolOptions
{
    /// <summary>Full path of WheelConvt.Worker.exe.</summary>
    public required string WorkerPath { get; init; }

    public int MaxWorkers { get; init; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    public SandboxLimits Limits { get; init; } = SandboxLimits.Default;

    /// <summary>Base wall-clock cap per conversion (the CPU cap alone misses a worker stuck waiting).</summary>
    public TimeSpan WallClock { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>Extra wall-clock time per MB of input, so big photos on slow PCs are not cut off.</summary>
    public TimeSpan WallClockPerMegabyte { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Hard ceiling for the scaled wall clock.</summary>
    public TimeSpan MaxWallClock { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Upper bound on output bytes accepted from a worker.</summary>
    public long MaxOutputBytes { get; init; } = 4L * 1024 * 1024 * 1024;

    public bool StoreInstall { get; init; }

    public string ContainerName { get; init; } = AppContainerProfile.DefaultName;
}

/// <summary>
/// Runs conversions in sandboxed worker processes (AppContainer + job object). Workers are reused
/// across conversions and replaced after any crash, timeout, limit hit or protocol violation.
/// Everything a worker sends back is treated as untrusted: frame sizes, types and total output are
/// bounded, and a worker that misbehaves is killed.
/// </summary>
public sealed class SandboxedWorkerPool : IConversionRunner, IToolRunner, IPreviewRunner, IDataRunner, IDisposable
{
    private readonly WorkerPoolOptions _options;
    private readonly AppContainerProfile _container;
    private readonly SemaphoreSlim _slots;
    private readonly Stack<SandboxedProcess> _idle = new();
    private readonly HashSet<SandboxedProcess> _all = [];
    private readonly object _gate = new();
    private int _started;
    private bool _disposed;

    public SandboxedWorkerPool(WorkerPoolOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!File.Exists(options.WorkerPath))
        {
            throw new FileNotFoundException("Worker executable not found.", Path.GetFileName(options.WorkerPath));
        }

        _options = options;
        if (options.StoreInstall)
        {
            // Windows owns access to the immutable package directory. Never edit its ACL.
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            _container = AppContainerProfile.CreateOrOpen($"WheelConvt.StoreWorker.{process.SessionId}");
        }
        else
        {
            _container = AppContainerProfile.CreateOrOpen(options.ContainerName);
            _container.GrantReadExecute(Path.GetDirectoryName(Path.GetFullPath(options.WorkerPath))!);
        }
        _slots = new SemaphoreSlim(options.MaxWorkers, options.MaxWorkers);
        CleanContainerTemp(_container);
    }

    /// <summary>Workers killed mid-conversion can leave decoder temp files in the container's own
    /// Temp folder (never anywhere else). Remove stale ones at start-up.</summary>
    private static void CleanContainerTemp(AppContainerProfile container)
    {
        var temp = new DirectoryInfo(Path.Combine(container.FolderPath, "Temp"));
        if (!temp.Exists)
        {
            return;
        }

        foreach (var file in temp.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
        {
            if (file.LastWriteTimeUtc > DateTime.UtcNow.AddHours(-1))
            {
                continue; // may belong to a worker of another running instance
            }

            try
            {
                file.Delete();
            }
            catch (IOException)
            {
                // In use by a live worker; it will be removed on a later start.
            }
            catch (UnauthorizedAccessException)
            {
                // Same as above.
            }
        }
    }

    /// <summary>How many worker processes have been started so far (tests: reuse and replacement).</summary>
    public int WorkersStarted => Volatile.Read(ref _started);

    /// <summary>Process ids of live workers (tests use this to simulate a crash).</summary>
    internal IReadOnlyList<uint> LiveWorkerIds
    {
        get
        {
            lock (_gate)
            {
                return [.. _all.Select(w => w.ProcessId)];
            }
        }
    }

    public Task<ConversionOutcome> RunAsync(ConversionJob job, Stream input, Stream output, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(progress);
        return RunCoreAsync((stdin, ct) => SendAsync(stdin, job, input, ct), KnownLength(input), 1, output, progress, cancellationToken);
    }

    /// <summary>A tool job (protocol v2): the request, then each input in order.</summary>
    public Task<ConversionOutcome> RunAsync(ToolJob job, IReadOnlyList<Stream> inputs, Stream output, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(progress);
        if (inputs.Count == 0 || inputs.Count != job.InputFormats.Count)
        {
            throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
        }

        if (inputs.Count > WorkerLimits.MaxToolInputs)
        {
            throw new ConversionException(ConversionErrorCode.TooLarge); // refused before any worker starts
        }

        var total = inputs.Sum(KnownLength);
        if (total > WorkerLimits.MaxToolInputBytes)
        {
            throw new ConversionException(ConversionErrorCode.TooLarge);
        }

        return RunCoreAsync((stdin, ct) => SendToolAsync(stdin, job, inputs, ct), total, inputs.Count, output, progress, cancellationToken);
    }

    /// <summary>The crop selector's preview (T9): the worker decodes, the app only gets raw pixels,
    /// at most <see cref="ImagePreview.MaxSide"/>² × 4 bytes, checked before use.</summary>
    public async Task<ImagePreview> PreviewAsync(Stream input, ImageFormat format, ConversionOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        using var pixels = new BoundedBuffer((long)ImagePreview.MaxSide * ImagePreview.MaxSide * 4);
        WorkerPreviewResult? result = null;
        await RunCoreAsync(
            (stdin, ct) => SendPreviewAsync(stdin, format, options, input, ct),
            KnownLength(input),
            pixels,
            new Progress<ConversionProgress>(),
            (type, payload, _) =>
            {
                if (type != FrameType.PreviewResult)
                {
                    return null;
                }

                result = Frames.ReadJson<WorkerPreviewResult>(payload);
                return ConversionOutcome.Plain;
            },
            cancellationToken).ConfigureAwait(false);
        try
        {
            return result!.ToPreview(pixels.ToArray(), options.Limits);
        }
        catch (WorkerProtocolException ex)
        {
            throw new ConversionException(ConversionErrorCode.WorkerCrashed, ex); // a worker that lies about its pixels isn't trusted
        }
    }

    private Task<ConversionOutcome> RunCoreAsync(Func<Stream, CancellationToken, Task> send, long inputBytes, int inputCount, Stream output, IProgress<ConversionProgress> progress, CancellationToken cancellationToken) =>
        RunCoreAsync(send, inputBytes, output, progress, (type, payload, written) => type == FrameType.Result ? Frames.ReadJson<WorkerResult>(payload).ToOutcome(inputCount, written) : null, cancellationToken);

    private async Task<ConversionOutcome> RunCoreAsync(Func<Stream, CancellationToken, Task> send, long inputBytes, Stream output, IProgress<ConversionProgress> progress, Func<FrameType, byte[], long, ConversionOutcome?> finish, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
        SandboxedProcess? worker = null;
        var reusable = false;
        try
        {
            worker = Acquire();
            var wallClock = WallClockFor(inputBytes);
            worker.SetCpuBudget(wallClock * Math.Clamp(Environment.ProcessorCount, 1, 8));
            using var timeout = new CancellationTokenSource(wallClock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

            // Blocking pipe I/O can't observe a token; killing the worker unblocks it.
            await using var killOnCancel = linked.Token.Register(worker.Kill).ConfigureAwait(false);
            try
            {
                var outcome = await ExchangeAsync(worker, send, output, progress, finish, linked.Token).ConfigureAwait(false);
                reusable = !worker.HasExited;
                return outcome;
            }
            catch (ConversionException ex) when (ex.Code is ConversionErrorCode.DiskFull or ConversionErrorCode.CannotWriteOutput)
            {
                worker.Kill();
                throw;
            }
            catch (ConversionException ex) when (ex.Code is not (ConversionErrorCode.OutOfMemory or ConversionErrorCode.Internal))
            {
                reusable = !worker.HasExited && !linked.IsCancellationRequested;
                throw;
            }
            catch (Exception ex) when (ex is not ConversionException)
            {
                worker.Kill();
                await WaitForExitAsync(worker).ConfigureAwait(false);
                if (cancellationToken.IsCancellationRequested)
                {
                    throw new ConversionException(ConversionErrorCode.Cancelled, ex);
                }

                if (timeout.IsCancellationRequested)
                {
                    throw new ConversionException(ConversionErrorCode.TimedOut, ex);
                }

                throw new ConversionException(
                    worker.Classify() switch
                    {
                        SandboxExit.MemoryLimit => ConversionErrorCode.OutOfMemory,
                        SandboxExit.CpuLimit => ConversionErrorCode.TimedOut,
                        _ => worker.MemoryLimitHit ? ConversionErrorCode.OutOfMemory : ConversionErrorCode.WorkerCrashed,
                    },
                    ex);
            }
        }
        finally
        {
            if (worker is not null)
            {
                Release(worker, reusable);
            }

            _slots.Release();
        }
    }

    private static long KnownLength(Stream input)
    {
        try
        {
            return input.CanSeek ? input.Length : 0;
        }
        catch (NotSupportedException)
        {
            return 0; // unknown length: base timeout only
        }
    }

    private TimeSpan WallClockFor(long inputBytes)
    {
        var scaled = _options.WallClock + (_options.WallClockPerMegabyte * (inputBytes / (1024 * 1024)));
        return scaled < _options.MaxWallClock ? scaled : _options.MaxWallClock;
    }

    private async Task<ConversionOutcome> ExchangeAsync(SandboxedProcess worker, Func<Stream, CancellationToken, Task> sendRequest, Stream output, IProgress<ConversionProgress> progress, Func<FrameType, byte[], long, ConversionOutcome?> finish, CancellationToken ct)
    {
        // Send and receive concurrently so neither side can block the other on a full pipe.
        var send = Task.Run(() => sendRequest(worker.StandardInput, ct), ct);
        var receive = Task.Run(() => ReceiveAsync(worker.StandardOutput, output, progress, finish, ct), ct);
        try
        {
            await send.ConfigureAwait(false);
        }
        catch (IOException)
        {
            // The worker may stop reading early (e.g. refused the input as too large) and close the
            // pipe; its answer arrives on the receive side.
        }

        return await receive.ConfigureAwait(false);
    }

    public async Task<byte[]> RunDataAsync(DataJob job, Stream input, CancellationToken ct)
    {
        var length = KnownLength(input);
        if (length > DataFormats.MaxInput)
        {
            throw new ConversionException(ConversionErrorCode.TooLarge);
        }

        using var output = new BoundedBuffer(job == DataJob.Inspect ? 1 : DataFormats.MaxOutput);
        async Task Send(Stream stdin, CancellationToken token)
        {
            await Frames.WriteJsonAsync(stdin, FrameType.DataRequest, job, token).ConfigureAwait(false);
            await SendBodyAsync(stdin, input, token).ConfigureAwait(false);
        }

        await RunCoreAsync(Send, length, 1, output, new Progress<ConversionProgress>(), ct).ConfigureAwait(false);
        return output.ToArray();
    }

    private static async Task SendAsync(Stream stdin, ConversionJob job, Stream input, CancellationToken ct)
    {
        await Frames.WriteJsonAsync(stdin, FrameType.Request, new WorkerRequest(job.From, job.To, job.Options), ct).ConfigureAwait(false);
        await SendBodyAsync(stdin, input, ct).ConfigureAwait(false);
    }

    private static async Task SendBodyAsync(Stream stdin, Stream input, CancellationToken ct)
    {
        var buffer = new byte[Frames.DataChunk];
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await Frames.WriteAsync(stdin, FrameType.Data, buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }

        await Frames.WriteAsync(stdin, FrameType.End, ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false);
        await stdin.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task SendPreviewAsync(Stream stdin, ImageFormat format, ConversionOptions options, Stream input, CancellationToken ct)
    {
        await Frames.WriteJsonAsync(stdin, FrameType.PreviewRequest, new WorkerPreviewRequest(format, options), ct).ConfigureAwait(false);
        var buffer = new byte[Frames.DataChunk];
        int read;
        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await Frames.WriteAsync(stdin, FrameType.Data, buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }

        await Frames.WriteAsync(stdin, FrameType.End, ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false);
        await stdin.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task SendToolAsync(Stream stdin, ToolJob job, IReadOnlyList<Stream> inputs, CancellationToken ct)
    {
        await Frames.WriteJsonAsync(stdin, FrameType.ToolRequest, new WorkerToolRequest(job.Parameters, job.InputFormats, job.Options), ct).ConfigureAwait(false);
        var buffer = new byte[Frames.DataChunk];
        foreach (var input in inputs)
        {
            int read;
            while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await Frames.WriteAsync(stdin, FrameType.Data, buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            }

            await Frames.WriteAsync(stdin, FrameType.End, ReadOnlyMemory<byte>.Empty, ct).ConfigureAwait(false);
        }

        await stdin.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Reads progress, output and errors until <paramref name="finish"/> accepts a frame as the
    /// answer; any other frame is a protocol error.</summary>
    private async Task<ConversionOutcome> ReceiveAsync(Stream stdout, Stream output, IProgress<ConversionProgress> progress, Func<FrameType, byte[], long, ConversionOutcome?> finish, CancellationToken ct)
    {
        long written = 0;
        while (true)
        {
            var frame = await Frames.ReadAsync(stdout, ct).ConfigureAwait(false)
                ?? throw new WorkerProtocolException("Worker closed the pipe without answering.");
            switch (frame.Type)
            {
                case FrameType.Progress:
                    var p = Frames.ReadJson<WorkerProgress>(frame.Payload);
                    progress.Report(new ConversionProgress(p.Stage, Math.Clamp(p.Fraction, 0, 1)));
                    break;
                case FrameType.Data:
                    written += frame.Payload.Length;
                    if (written > _options.MaxOutputBytes)
                    {
                        throw new WorkerProtocolException("Worker output exceeds the limit.");
                    }

                    try
                    {
                        await output.WriteAsync(frame.Payload, ct).ConfigureAwait(false);
                    }
                    catch (IOException ex)
                    {
                        throw Files.OutputSpace.Failure(ex);
                    }

                    break;
                case FrameType.Error:
                    var e = Frames.ReadJson<WorkerError>(frame.Payload);
                    throw new ConversionException(Enum.IsDefined(e.Code) ? e.Code : ConversionErrorCode.Internal);
                default:
                    return finish(frame.Type, frame.Payload, written) ?? throw new WorkerProtocolException("Unexpected frame from worker.");
            }
        }
    }

    private SandboxedProcess Acquire()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            while (_idle.TryPop(out var idle))
            {
                if (!idle.HasExited)
                {
                    return idle;
                }

                _all.Remove(idle);
                idle.Dispose();
            }
        }

        var worker = SandboxedProcess.Start(_container, _options.WorkerPath, [], _options.Limits);
        Interlocked.Increment(ref _started);
        lock (_gate)
        {
            _all.Add(worker);
        }

        return worker;
    }

    private void Release(SandboxedProcess worker, bool reusable)
    {
        lock (_gate)
        {
            if (reusable && !_disposed && !worker.HasExited)
            {
                _idle.Push(worker);
                return;
            }

            _all.Remove(worker);
        }

        worker.Dispose();
    }

    private static async Task WaitForExitAsync(SandboxedProcess worker)
    {
        for (var i = 0; i < 100 && !worker.HasExited; i++)
        {
            await Task.Delay(20).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        SandboxedProcess[] all;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            all = [.. _all];
            _all.Clear();
            _idle.Clear();
        }

        foreach (var w in all)
        {
            w.Dispose();
        }

        _slots.Dispose();
        if (_options.StoreInstall)
        {
            _ = SandboxMethods.DeleteAppContainerProfile(_container.Name);
        }
    }
}

/// <summary>An in-memory output that refuses to grow past <paramref name="limit"/> bytes (a worker can't
/// make the app hold more than a preview's worth of pixels).</summary>
internal sealed class BoundedBuffer(long limit) : MemoryStream
{
    public override void Write(byte[] buffer, int offset, int count)
    {
        Check(count);
        base.Write(buffer, offset, count);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        Check(buffer.Length);
        base.Write(buffer);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        Check(count);
        return base.WriteAsync(buffer, offset, count, cancellationToken);
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Check(buffer.Length);
        return base.WriteAsync(buffer, cancellationToken);
    }

    public override void WriteByte(byte value)
    {
        Check(1);
        base.WriteByte(value);
    }

    private void Check(long count)
    {
        if (Length + count > limit)
        {
            throw new WorkerProtocolException("Worker output exceeds the limit.");
        }
    }
}
