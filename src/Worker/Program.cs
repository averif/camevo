using WheelConvt.Core.Conversion;
using WheelConvt.Core.Worker;
using WheelConvt.Engines.Images;

namespace WheelConvt.Worker;

/// <summary>
/// Request loop: Request → input Data… → End, answered by Progress…, output Data…, then Result or
/// Error. One request at a time; the process is reused until the app closes stdin or kills it.
/// Never logs anything (stderr is not connected) and never sees a file name.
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
