using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;
using WheelConvt.App.Resources;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Files;

namespace WheelConvt.App.Actions;

internal sealed class ActionService(Action<string> notify, Action<PixelPoint> convert) : IDisposable
{
    private readonly IFileTransfer _transfer = new FileTransfer();
    private ShelfWindow? _shelf;
    private ShareWindow? _share;
    private bool _busy;
    private bool _disposed;

    public async Task RunAsync(FileAction action, IReadOnlyList<string> selection)
    {
        if (_busy)
        {
            notify(Strings.ActionBusy);
            return;
        }
        _busy = true;
        try
        {
            var paths = ActionPaths.Normalize(selection);
            switch (action)
            {
                case FileAction.CopyPath:
                    Clipboard.SetText(ActionPaths.ClipboardText(paths));
                    notify(Strings.Format(Strings.PathCopied, paths.Length));
                    break;
                case FileAction.Copy:
                case FileAction.Move:
                    var move = action == FileAction.Move;
                    var dialog = new OpenFolderDialog { Title = move ? Strings.MoveDestination : Strings.CopyDestination };
                    if (dialog.ShowDialog() != true || _disposed)
                    {
                        return;
                    }

                    if (move && MessageBox.Show(Strings.Format(Strings.MoveConfirm, paths.Length, dialog.FolderName),
                        action.Label(), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    {
                        return;
                    }
                    var result = await _transfer.RunAsync(paths, dialog.FolderName, move);
                    if (!_disposed)
                    {
                        notify(result switch
                        {
                            TransferResult.Completed => Strings.Format(Strings.ActionDone, action.Label(), paths.Length),
                            TransferResult.Invalid => Strings.ActionInvalid,
                            _ => Strings.ActionPartial,
                        });
                    }
                    break;
                case FileAction.Float:
                    if (_shelf == null)
                    {
                        _shelf = new ShelfWindow(convert, notify);
                        _shelf.Closed += (_, _) => _shelf = null;
                    }
                    _shelf.Add(paths);
                    _shelf.Show();
                    _shelf.Activate();
                    break;
                case FileAction.Share:
                    _share?.Close();
                    _share = new ShareWindow(paths);
                    _share.Closed += (_, _) => _share = null;
                    _share.Show();
                    break;
                case FileAction.Terminal:
                    var folder = await Task.Run(() => Directory.Exists(paths[0]) ? paths[0] : Path.GetDirectoryName(paths[0]));
                    if (_disposed)
                    {
                        return;
                    }

                    if (folder == null || !await Task.Run(() => Directory.Exists(folder)))
                    {
                        throw new DirectoryNotFoundException();
                    }

                    if (_disposed)
                    {
                        return;
                    }
                    try
                    {
                        using var terminal = Process.Start(Terminal(folder));
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        using var fallback = Process.Start(Terminal(folder, useAlias: false));
                    }
                    break;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!_disposed)
            {
                notify(Strings.ActionFailed);
            }
        }
        finally { _busy = false; }
    }

    // Never interpolate a selected path into a command or search its directory for executables.
    internal static ProcessStartInfo Terminal(string folder, bool useAlias = true)
    {
        var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "wt.exe");
        var ps = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var info = new ProcessStartInfo { UseShellExecute = false, WorkingDirectory = folder };
        if (useAlias && File.Exists(wt))
        {
            info.FileName = wt;
            info.ArgumentList.Add("-d");
            info.ArgumentList.Add(".");
        }
        else if (File.Exists(ps))
        {
            info.FileName = ps;
            info.ArgumentList.Add("-NoProfile");
            info.ArgumentList.Add("-NoExit");
        }
        else
        {
            info.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            info.ArgumentList.Add("/d");
        }
        return info;
    }

    public void Dispose()
    {
        _disposed = true;
        _share?.Close();
        _shelf?.Close();
    }
}
