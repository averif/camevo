using System.Runtime.InteropServices;
using WheelConvt.Core.Interaction;
using static WheelConvt.Native.Shell.ShellMethods;

namespace WheelConvt.Native.Shell;

/// <summary>Reads what is selected in the File Explorer window (or Desktop) in front.</summary>
public interface IShellSelectionReader
{
    Task<ShellSelection> ReadAsync(nint foregroundWindow, CancellationToken cancellationToken);
}

/// <summary>
/// File Explorer's selection through the Shell's own automation objects (PHASE2_PLAN.md section 7, T10):
/// <c>ShellWindows</c> → the window whose HWND is in front (the Desktop through <c>FindWindowSW</c> with
/// <c>SWC_DESKTOP</c>) → its view's <c>SelectedItems</c> → real file-system paths. On a separate STA
/// thread with a time limit, so a hung Explorer can't freeze the app: past it, the answer is "no answer"
/// and the thread is left to finish (or not) on its own. Never writes anything; never logs paths.
/// </summary>
public sealed class ExplorerSelectionReader(TimeSpan? timeout = null) : IShellSelectionReader
{
    public TimeSpan Timeout { get; } = timeout ?? TimeSpan.FromSeconds(1);

    public async Task<ShellSelection> ReadAsync(nint foregroundWindow, CancellationToken cancellationToken)
    {
        var kind = KindOf(foregroundWindow);
        if (kind == WindowKind.Other)
        {
            return ShellSelection.NotExplorer;
        }

        var result = new TaskCompletionSource<ShellSelection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                result.TrySetResult(Read(foregroundWindow, kind));
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidComObjectException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or ArgumentException or UnauthorizedAccessException)
            {
                result.TrySetResult(ShellSelection.NoAnswer); // Explorer closed the window, refused, or changed shape
            }
        })
        { IsBackground = true, Name = "ExplorerSelection" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        try
        {
            return await result.Task.WaitAsync(Timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return ShellSelection.NoAnswer;
        }
    }

    internal enum WindowKind
    {
        Other,
        Explorer,
        Desktop,
    }

    internal static WindowKind KindOf(nint hwnd) => hwnd == 0 ? WindowKind.Other : ClassName(hwnd) switch
    {
        "CabinetWClass" => WindowKind.Explorer,
        "Progman" or "WorkerW" => WindowKind.Desktop,
        _ => WindowKind.Other,
    };

    private static ShellSelection Read(nint hwnd, WindowKind kind)
    {
        var type = Type.GetTypeFromCLSID(CLSID_ShellWindows, throwOnError: true)!;
        var windows = (IShellWindows)Activator.CreateInstance(type)!;
        try
        {
            object? view = kind == WindowKind.Desktop ? DesktopView(windows) : ExplorerView(windows, hwnd);
            return view is null ? ShellSelection.NoAnswer : Selected(view);
        }
        finally
        {
            Marshal.FinalReleaseComObject(windows);
        }
    }

    private static object? DesktopView(IShellWindows windows)
    {
        object location = CSIDL_DESKTOP;
        object? root = null;
        dynamic? desktop = windows.FindWindowSW(ref location, ref root, SWC_DESKTOP, out _, SWFO_NEEDDISPATCH);
        return desktop?.Document;
    }

    /// <summary>The view of the window in front. Windows 11 tabs share one window: the active tab is the
    /// first "ShellTabWindowClass" child (front of the z-order), matched through the tab's own window
    /// handle; failing that, the visible tab; failing that, the first one (risk R3's fallback).</summary>
    private static object? ExplorerView(IShellWindows windows, nint hwnd)
    {
        var candidates = new List<(dynamic Window, nint Tab)>();
        var count = windows.Count;
        for (var i = 0; i < count; i++)
        {
            dynamic? w = windows.Item(i);
            if (w is null)
            {
                continue;
            }

            if ((nint)Convert.ToInt64(w.HWND) == hwnd)
            {
                candidates.Add((w, TabWindow(w)));
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        var activeTab = FindWindowEx(hwnd, 0, "ShellTabWindowClass", null);
        var chosen = candidates.FirstOrDefault(c => activeTab != 0 && c.Tab == activeTab);
        if (chosen.Window is null)
        {
            chosen = candidates.FirstOrDefault(c => c.Tab != 0 && IsWindowVisible(c.Tab));
        }

        return (chosen.Window ?? candidates[0].Window).Document;
    }

    private static nint TabWindow(object window)
    {
        if (window is not IServiceProvider services || services.QueryService(SID_STopLevelBrowser, IID_IShellBrowser, out var pointer) < 0 || pointer == 0)
        {
            return 0;
        }

        try
        {
            return Marshal.GetObjectForIUnknown(pointer) is IShellBrowser browser && browser.GetWindow(out var tab) >= 0 ? tab : 0;
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    /// <summary>The selected items: a real path when the item is part of the file system, otherwise
    /// null (virtual). Stops at <see cref="ShellSelection.MaxItems"/>.</summary>
    private static ShellSelection Selected(dynamic view)
    {
        dynamic items = view.SelectedItems();
        int count = items.Count;
        if (count > ShellSelection.MaxItems)
        {
            return new ShellSelection(ShellSelectionStatus.Read, [], TooMany: true);
        }

        var result = new List<ShellItem>(count);
        for (var i = 0; i < count; i++)
        {
            dynamic item = items.Item(i);
            bool fileSystem = item.IsFileSystem;
            string? path = fileSystem ? item.Path as string : null;
            result.Add(new ShellItem(string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path) ? null : path));
        }

        return new ShellSelection(ShellSelectionStatus.Read, result);
    }
}
