using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Worker;
using WheelConvt.Engines.Images;
using WheelConvt.Engines.Images.Tools;

namespace WheelConvt.Worker;

/// <summary>
/// Request loop: Request → input Data… → End (a conversion), or ToolRequest → for each input: Data… →
/// End (a tool job), answered by Progress…, output Data…, then Result or Error. One request at a time;
/// the process is reused until the app closes stdin or kills it. Never logs anything (stderr is not
/// connected) and never sees a file name.
/// </summary>
internal static class Program
{
    private const int ExitAfterOutOfMemory = 5;
    private const int ExitAfterInternalError = 6;
    private const int ExitProtocolError = 7;

    public static async Task<int> Main()
    {
        await using var stdin = Console.OpenStandardInput();
        await using var stdout = Console.OpenStandardOutput();
        var writeLock = new object();
        var converter = new ImageConverter();

        while (true)
        {
            (FrameType Type, byte[] Payload)? frame;
            try
            {
                frame = await Frames.ReadAsync(stdin, CancellationToken.None).ConfigureAwait(false);
            }
            catch (WorkerProtocolException)
            {
                return ExitProtocolError;
            }

            if (frame is null)
            {
                return 0; // app closed the pipe: clean shutdown
            }

            if (frame.Value.Type == FrameType.DataRequest)
            {
                using var data = new FrameInputStream(stdin);
                try
                {
                    var job = Frames.ReadJson<DataJob>(frame.Value.Payload);
                    using var result = new FrameOutputStream(stdout, writeLock);
                    var engine = new DataEngine();
                    await engine.ConvertAsync(new DataRequest(job, data, result), new SyncProgress(stdout, writeLock), CancellationToken.None);
                    Send(stdout, writeLock, FrameType.Result, new WorkerResult([]));
                }
                catch (OutOfMemoryException)
                {
                    Send(stdout, writeLock, FrameType.Error, new WorkerError(ConversionErrorCode.OutOfMemory));
                    return ExitAfterOutOfMemory;
                }
                catch (Exception ex)
                {
                    await data.DrainAsync(CancellationToken.None);
                    var failure = ex is ConversionException error ? error.Code : ConversionErrorCode.Corrupt;
                    Send(stdout, writeLock, FrameType.Error, new WorkerError(failure));
                }

                continue;
            }

            if (frame.Value.Type == FrameType.ToolRequest)
            {
                var exit = await RunToolAsync(frame.Value.Payload, stdin, stdout, writeLock).ConfigureAwait(false);
                if (exit is { } code)
                {
                    return code;
                }

                continue;
            }

            if (frame.Value.Type == FrameType.PreviewRequest)
            {
                var exit = await RunPreviewAsync(frame.Value.Payload, stdin, stdout, writeLock).ConfigureAwait(false);
                if (exit is { } code)
                {
                    return code;
                }

                continue;
            }

            if (frame.Value.Type != FrameType.Request)
            {
                return ExitProtocolError;
            }

            var request = Frames.ReadJson<WorkerRequest>(frame.Value.Payload);
            var input = new FrameInputStream(stdin);
            var output = new FrameOutputStream(stdout, writeLock);
            var progress = new SyncProgress(stdout, writeLock);
            try
            {
                var outcome = await converter.ConvertAsync(
                    new ConversionRequest(input, request.From, request.To, request.Options, output),
                    progress,
                    CancellationToken.None).ConfigureAwait(false);
                await input.DrainAsync(CancellationToken.None).ConfigureAwait(false);
                Send(stdout, writeLock, FrameType.Result, new WorkerResult(outcome.Notes));
            }
            catch (ConversionException ex)
            {
                DebugReport(ex);
                await input.DrainAsync(CancellationToken.None).ConfigureAwait(false);
                Send(stdout, writeLock, FrameType.Error, new WorkerError(ex.Code));
            }
            catch (OutOfMemoryException)
            {
                // The heap may be in a bad state: report, then exit so the app starts a fresh worker.
                Send(stdout, writeLock, FrameType.Error, new WorkerError(ConversionErrorCode.OutOfMemory));
                return ExitAfterOutOfMemory;
            }
            catch (WorkerProtocolException)
            {
                return ExitProtocolError;
            }
            catch (Exception ex)
            {
                DebugReport(ex);
                Send(stdout, writeLock, FrameType.Error, new WorkerError(ConversionErrorCode.Internal));
                return ExitAfterInternalError;
            }
            finally
            {
                GC.Collect();
            }
        }
    }

    /// <summary>One tool job. Returns an exit code when the worker must stop, null to keep serving.</summary>
    private static async Task<int?> RunToolAsync(byte[] payload, Stream stdin, Stream stdout, object writeLock)
    {
        WorkerToolRequest request;
        try
        {
            request = Frames.ReadJson<WorkerToolRequest>(payload);
        }
        catch (WorkerProtocolException)
        {
            return ExitProtocolError; // can't know how many inputs follow, so can't stay in sync
        }

        if (request.Inputs is null || request.Inputs.Count is 0 or > WorkerLimits.MaxToolInputs || request.Parameters is null || request.Options is null)
        {
            // The inputs can't be skipped safely either: answer, then let the app start a fresh worker.
            Send(stdout, writeLock, FrameType.Error, new WorkerError(request.Inputs?.Count > WorkerLimits.MaxToolInputs ? ConversionErrorCode.TooLarge : ConversionErrorCode.InvalidToolSettings));
            return ExitProtocolError;
        }

        var inputs = new SequencedInputs(stdin, request.Inputs.Count, WorkerLimits.MaxToolInputBytes);
        var output = new FrameOutputStream(stdout, writeLock);
        var progress = new SyncProgress(stdout, writeLock);
        try
        {
            if (!Enum.IsDefined(request.Parameters.Tool) || !ImageTools.Implemented.TryGetValue(request.Parameters.Tool, out var tool) || !request.Inputs.All(Enum.IsDefined))
            {
                throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
            }

            var outcome = await tool.RunAsync(
                new ToolRequest([.. inputs.Streams.Select((s, i) => new ToolInput(s, request.Inputs[i]))], request.Parameters, request.Options, output),
                progress,
                CancellationToken.None).ConfigureAwait(false);
            await inputs.DrainAllAsync(CancellationToken.None).ConfigureAwait(false);
            Send(stdout, writeLock, FrameType.Result, new WorkerResult(outcome.Notes, outcome.Skipped, outcome.FailedInputs));
            return null;
        }
        catch (ConversionException ex)
        {
            DebugReport(ex);
            await inputs.DrainAllAsync(CancellationToken.None).ConfigureAwait(false);
            Send(stdout, writeLock, FrameType.Error, new WorkerError(ex.Code));
            return null;
        }
        catch (OutOfMemoryException)
        {
            Send(stdout, writeLock, FrameType.Error, new WorkerError(ConversionErrorCode.OutOfMemory));
            return ExitAfterOutOfMemory;
        }
        catch (WorkerProtocolException)
        {
            return ExitProtocolError;
        }
        catch (Exception ex)
        {
            DebugReport(ex);
            Send(stdout, writeLock, FrameType.Error, new WorkerError(ConversionErrorCode.Internal));
            return ExitAfterInternalError;
        }
        finally
        {
            GC.Collect();
        }
    }

    /// <summary>The crop selector's preview (T9): one image in, raw upright pixels out.</summary>
    private static async Task<int?> RunPreviewAsync(byte[] payload, Stream stdin, Stream stdout, object writeLock)
    {
        WorkerPreviewRequest request;
        try
        {
            request = Frames.ReadJson<WorkerPreviewRequest>(payload);
        }
        catch (WorkerProtocolException)
        {
            return ExitProtocolError;
        }

        var input = new FrameInputStream(stdin);
        try
        {
            if (request.Options is null || !Enum.IsDefined(request.Format))
            {
                throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
            }

            var preview = await PreviewRenderer.RenderAsync(input, request.Format, request.Options, CancellationToken.None).ConfigureAwait(false);
            await input.DrainAsync(CancellationToken.None).ConfigureAwait(false);
            using (var output = new FrameOutputStream(stdout, writeLock))
            {
                await output.WriteAsync(preview.Bgra, CancellationToken.None).ConfigureAwait(false);
                await output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            }

            Send(stdout, writeLock, FrameType.PreviewResult, new WorkerPreviewResult(preview.Width, preview.Height, preview.SourceWidth, preview.SourceHeight, preview.Notes));
            return null;
        }
        catch (ConversionException ex)
        {
            DebugReport(ex);
            await input.DrainAsync(CancellationToken.None).ConfigureAwait(false);
            Send(stdout, writeLock, FrameType.Error, new WorkerError(ex.Code));
            return null;
        }
        catch (OutOfMemoryException)
        {
            Send(stdout, writeLock, FrameType.Error, new WorkerError(ConversionErrorCode.OutOfMemory));
            return ExitAfterOutOfMemory;
        }
        catch (WorkerProtocolException)
        {
            return ExitProtocolError;
        }
        catch (Exception ex)
        {
            DebugReport(ex);
            Send(stdout, writeLock, FrameType.Error, new WorkerError(ConversionErrorCode.Internal));
            return ExitAfterInternalError;
        }
        finally
        {
            GC.Collect();
        }
    }

    // Opt-in developer diagnostics only: the sandbox launcher never passes this variable, so it can't
    // be switched on in the product. Exception type and stack only, never messages (they may contain
    // data from the file) and never paths (the worker has none).
    private static void DebugReport(Exception ex)
    {
        if (Environment.GetEnvironmentVariable("WHEELCONVT_WORKER_DEBUG") != "1")
        {
            return;
        }

        for (var e = ex; e is not null; e = e.InnerException)
        {
            Console.Error.WriteLine(e.GetType().FullName);
            Console.Error.WriteLine(e.StackTrace);
        }
    }

    private static void Send<T>(Stream stdout, object writeLock, FrameType type, T message)
    {
        lock (writeLock)
        {
            Frames.WriteJsonAsync(stdout, type, message, CancellationToken.None).GetAwaiter().GetResult();
            stdout.Flush();
        }
    }

    /// <summary>Writes progress frames synchronously, in order with the data frames.</summary>
    private sealed class SyncProgress(Stream stdout, object writeLock) : IProgress<ConversionProgress>
    {
        public void Report(ConversionProgress value) =>
            Send(stdout, writeLock, FrameType.Progress, new WorkerProgress(value.Stage, value.Fraction));
    }
}
