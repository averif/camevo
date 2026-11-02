using WheelConvt.Core.Wheel;
using static WheelConvt.Native.Interaction.InputMethods;

namespace WheelConvt.Native.Interaction;

public interface IScreen
{
    /// <summary>Work area (excluding the taskbar) of the monitor nearest to the point, physical pixels.</summary>
    PixelRect WorkAreaAt(PixelPoint point);

    /// <summary>Effective DPI scale (1.0 = 96 DPI) of the monitor nearest to the point.</summary>
    double ScaleAt(PixelPoint point);

    /// <summary>Drag threshold in physical pixels (SM_CXDRAG / SM_CYDRAG).</summary>
    (int X, int Y) DragThreshold { get; }

    /// <summary>True while the button that drags (left, or right if swapped) is physically held.</summary>
    bool IsDragButtonDown { get; }

    nint ForegroundWindow { get; }
}

/// <summary>Per-monitor DPI v2 aware monitor queries. The process manifest must declare PerMonitorV2.</summary>
public sealed class Screen : IScreen
{
    public PixelRect WorkAreaAt(PixelPoint point)
    {
        var monitor = MonitorFromPoint(new POINT { X = point.X, Y = point.Y }, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
        {
            return new PixelRect(point.X - 1000, point.Y - 1000, point.X + 1000, point.Y + 1000);
        }

        var r = info.rcWork;
        return new PixelRect(r.Left, r.Top, r.Right, r.Bottom);
    }

    public double ScaleAt(PixelPoint point)
    {
        var monitor = MonitorFromPoint(new POINT { X = point.X, Y = point.Y }, MONITOR_DEFAULTTONEAREST);
        return GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out var dpi, out _) == 0 ? dpi / 96.0 : 1.0;
    }

    public (int X, int Y) DragThreshold => (Math.Max(1, GetSystemMetrics(SM_CXDRAG)), Math.Max(1, GetSystemMetrics(SM_CYDRAG)));

    // GetAsyncKeyState reads physical buttons; with swapped buttons the drag button is VK_RBUTTON.
    public bool IsDragButtonDown =>
        (GetAsyncKeyState(GetSystemMetrics(SM_SWAPBUTTON) != 0 ? VK_RBUTTON : VK_LBUTTON) & 0x8000) != 0;

    public nint ForegroundWindow => GetForegroundWindow();
}

/// <summary>Window-style helpers for the wheel overlay.</summary>
public static class OverlayWindow
{
    public const int WmMouseActivate = WM_MOUSEACTIVATE;
    public const int MaNoActivate = MA_NOACTIVATE;

    /// <summary>Topmost, no taskbar button, never activated (never steals focus).</summary>
    public static void MakeNonActivating(nint hwnd)
    {
        var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST);
    }

    /// <summary>The selection hotkey's wheel takes focus like a context menu (Q7, the one exception to
    /// rule 5); it is made non-activating again when it closes.</summary>
    public static void SetActivatable(nint hwnd, bool activatable)
    {
        var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, activatable ? ex & ~WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE);
    }

    /// <summary>Places the window so its center is at <paramref name="center"/> (physical pixels), keeping
    /// its size as WPF chose it for that monitor's DPI.</summary>
    public static void CenterAt(nint hwnd, PixelPoint center, int expectedSize)
    {
        SetWindowPos(hwnd, HWND_TOPMOST, center.X - (expectedSize / 2), center.Y - (expectedSize / 2), expectedSize, expectedSize, SWP_NOACTIVATE);

        // Crossing into a monitor with another DPI makes WPF resize the window; re-center on the real size.
        if (GetWindowRect(hwnd, out var r))
        {
            var w = r.Right - r.Left;
            var h = r.Bottom - r.Top;
            if (r.Left != center.X - (w / 2) || r.Top != center.Y - (h / 2))
            {
                SetWindowPos(hwnd, HWND_TOPMOST, center.X - (w / 2), center.Y - (h / 2), 0, 0, SWP_NOACTIVATE | SWP_NOSIZE);
            }
        }
    }
}
