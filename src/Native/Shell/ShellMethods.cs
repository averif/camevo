using System.Runtime.InteropServices;

namespace WheelConvt.Native.Shell;

// Win32 and Shell declarations for the selection hotkey (T10). Checked against Microsoft Learn
// (RegisterHotKey, IShellWindows::FindWindowSW, ShellWindowTypeConstants, ShellWindowFindWindowOptions,
// FolderItem) and, for vtable order and GUIDs, the IDL files (exdisp.idl, servprov.idl, shobjidl.idl,
// shlguid.h), on 2026-11-02.
internal static partial class ShellMethods
{
    public const uint MOD_NOREPEAT = 0x4000;
    public const uint WM_HOTKEY = 0x0312;
    public const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;

    public const int SWC_DESKTOP = 0x8;
    public const int SWFO_NEEDDISPATCH = 0x1;
    public const int CSIDL_DESKTOP = 0;

    public static readonly Guid CLSID_ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    public static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    public static readonly Guid IID_IShellBrowser = new("000214E2-0000-0000-C000-000000000046");

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(nint hWnd, int id);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW", StringMarshalling = StringMarshalling.Utf16)]
    public static unsafe partial int GetClassName(nint hWnd, char* lpClassName, int nMaxCount);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint FindWindowEx(nint hWndParent, nint hWndChildAfter, string? lpszClass, string? lpszWindow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindowVisible(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out Interaction.InputMethods.POINT lpPoint);

    public static unsafe string ClassName(nint hwnd)
    {
        var buffer = stackalloc char[256];
        var length = GetClassName(hwnd, buffer, 256);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }
}

/// <summary>exdisp.idl IShellWindows (dual). Declared in vtable order; only Count, Item and
/// FindWindowSW are called.</summary>
[ComImport]
[Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IShellWindows
{
    int Count { get; }

    [return: MarshalAs(UnmanagedType.IDispatch)]
    object? Item(object index);

    [return: MarshalAs(UnmanagedType.IUnknown)]
    object NewEnum();

    void Register([MarshalAs(UnmanagedType.IDispatch)] object pid, int hwnd, int swClass, out int plCookie);

    void RegisterPending(int lThreadId, ref object pvarloc, ref object pvarlocRoot, int swClass, out int plCookie);

    void Revoke(int lCookie);

    void OnNavigate(int lCookie, ref object pvarLoc);

    void OnActivated(int lCookie, [MarshalAs(UnmanagedType.VariantBool)] bool fActive);

    [return: MarshalAs(UnmanagedType.IDispatch)]
    object? FindWindowSW(ref object pvarLoc, ref object? pvarLocRoot, int swClass, out int phwnd, int swfwOptions);

    void OnCreated(int lCookie, [MarshalAs(UnmanagedType.IUnknown)] object punk);

    void ProcessAttachDetach([MarshalAs(UnmanagedType.VariantBool)] bool fAttach);
}

/// <summary>servprov.idl IServiceProvider.</summary>
[ComImport]
[Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IServiceProvider
{
    [PreserveSig]
    int QueryService(in Guid guidService, in Guid riid, out nint ppvObject);
}

/// <summary>shobjidl.idl IShellBrowser, which derives from IOleWindow: GetWindow is its first slot, the
/// only one called here (the tab's own window, to tell which Windows 11 tab is active).</summary>
[ComImport]
[Guid("000214E2-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellBrowser
{
    [PreserveSig]
    int GetWindow(out nint phwnd);
}
