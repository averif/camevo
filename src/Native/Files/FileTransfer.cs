using WheelConvt.Core.Wheel;

namespace WheelConvt.Native.Files;

public enum TransferResult { Completed, Invalid, Interrupted }

public interface IFileTransfer
{
    Task<TransferResult> RunAsync(string[] sources, string destination, bool move);
}

public sealed class FileTransfer : IFileTransfer
{
    // Explorer supplies its own progress, cancellation, conflict handling and undo where available.
    public Task<TransferResult> RunAsync(string[] sources, string destination, bool move)
    {
        var completion = new TaskCompletionSource<TransferResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var paths = ActionPaths.Normalize(sources);
                var folder = ActionPaths.Normalize([destination])[0];
                if (!ActionPaths.ValidDestination(paths, folder, move) || !Directory.Exists(folder) ||
                    paths.Any(p => !Path.Exists(p) || p.Length >= 260) || folder.Length >= 260)
                {
                    completion.SetResult(TransferResult.Invalid);
                    return;
                }
                completion.SetResult(Transfer(paths, folder, move));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                completion.SetResult(TransferResult.Interrupted);
            }
        })
        { Name = "WheelConvt file transfer" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static unsafe TransferResult Transfer(string[] paths, string folder, bool move)
    {
        const ushort renameOnCollision = 0x0008, allowUndo = 0x0040;
        const uint moveFiles = 1, copyFiles = 2;
        fixed (char* from = string.Join('\0', paths) + "\0\0")
        fixed (char* to = folder + "\0\0")
        {
            var op = new RecycleBin.SHFILEOPSTRUCTW
            {
                wFunc = move ? moveFiles : copyFiles,
                pFrom = (nint)from,
                pTo = (nint)to,
                fFlags = renameOnCollision | allowUndo,
            };
            return RecycleBin.SHFileOperationW(ref op) == 0 && op.fAnyOperationsAborted == 0
                ? TransferResult.Completed : TransferResult.Interrupted;
        }
    }
}
