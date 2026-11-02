using WheelConvt.Core.Wheel;
using static WheelConvt.Native.Shell.ShellMethods;

namespace WheelConvt.Native.Shell;

/// <summary>Where the selection hotkey's wheel opens, and giving focus back afterwards (T10).</summary>
public static class ForegroundWindows
{
    public static PixelPoint Cursor() => GetCursorPos(out var p) ? new PixelPoint(p.X, p.Y) : new PixelPoint(0, 0);

    public static PixelRect? Bounds(nint hwnd) =>
        hwnd != 0 && Interaction.InputMethods.GetWindowRect(hwnd, out var r) && r.Right > r.Left && r.Bottom > r.Top
            ? new PixelRect(r.Left, r.Top, r.Right, r.Bottom)
            : null;

    /// <summary>Gives focus back to a window that still exists. Only our foreground process may do this.</summary>
    public static bool Activate(nint hwnd) => hwnd != 0 && IsWindow(hwnd) && SetForegroundWindow(hwnd);

    /// <summary>The cursor if it is over the window, otherwise the window's centre (PHASE2_PLAN.md
    /// section 7).</summary>
    public static PixelPoint WheelPosition(nint window, PixelPoint cursor) => Bounds(window) is { } b
        ? (cursor.X >= b.Left && cursor.X < b.Right && cursor.Y >= b.Top && cursor.Y < b.Bottom
            ? cursor
            : new PixelPoint((b.Left + b.Right) / 2, (b.Top + b.Bottom) / 2))
        : cursor;
}
