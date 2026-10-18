using System.Runtime.InteropServices;
using WheelConvt.Core.Interaction;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace WheelConvt.Native.Interaction;

/// <summary>IDropTarget (oleidl.idl, IID 00000122-…-46). Vtable order: DragEnter, DragOver, DragLeave, Drop.</summary>
[ComImport]
[Guid("00000122-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IOleDropTarget
{
    [PreserveSig]
    int DragEnter([In, MarshalAs(UnmanagedType.Interface)] ComTypes.IDataObject pDataObj, int grfKeyState, PointL pt, ref int pdwEffect);

    [PreserveSig]
    int DragOver(int grfKeyState, PointL pt, ref int pdwEffect);

    [PreserveSig]
    int DragLeave();

    [PreserveSig]
    int Drop([In, MarshalAs(UnmanagedType.Interface)] ComTypes.IDataObject pDataObj, int grfKeyState, PointL pt, ref int pdwEffect);
}

/// <summary>POINTL, passed by value.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct PointL
{
    public int X;
    public int Y;
}

/// <summary>IDropTargetHelper (shobjidl.idl, IID 4657278B-…). Vtable order: DragEnter, DragLeave, DragOver, Drop, Show.</summary>
[ComImport]
[Guid("4657278B-411B-11D2-839A-00C04FD918D0")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDropTargetHelper
{
    [PreserveSig]
    int DragEnter(nint hwndTarget, [In, MarshalAs(UnmanagedType.Interface)] ComTypes.IDataObject pDataObject, ref PointL ppt, int dwEffect);

    [PreserveSig]
    int DragLeave();

    [PreserveSig]
    int DragOver(ref PointL ppt, int dwEffect);

    [PreserveSig]
    int Drop([In, MarshalAs(UnmanagedType.Interface)] ComTypes.IDataObject pDataObject, ref PointL ppt, int dwEffect);

    [PreserveSig]
    int Show([MarshalAs(UnmanagedType.Bool)] bool fShow);
}

/// <summary>Reads real file paths (CF_HDROP) from a drag's data object. Never reads URLs or file contents.</summary>
public static partial class FileDropReader
{
    public const int MaxFiles = 10_000;
    private const short CF_HDROP = 15;
    private const int MaxPath = 32_767;

    public static DragPayload Read(ComTypes.IDataObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var format = new ComTypes.FORMATETC
        {
            cfFormat = CF_HDROP,
            dwAspect = ComTypes.DVASPECT.DVASPECT_CONTENT,
            lindex = -1,
            ptd = 0,
            tymed = ComTypes.TYMED.TYMED_HGLOBAL,
        };

        ComTypes.STGMEDIUM medium;
        try
        {
            data.GetData(ref format, out medium);
        }
        catch (COMException ex)
        {
            // e.g. 0x80040064 DV_E_FORMATETC from a web-page drag: no real files.
            return new DragPayload([], ex.HResult);
        }

        try
        {
            var count = DragQueryFileW(medium.unionmember, 0xFFFFFFFF, null, 0);
            var files = new List<string>((int)Math.Min(count, MaxFiles));
            for (uint i = 0; i < count && i < MaxFiles; i++)
            {
                var length = DragQueryFileW(medium.unionmember, i, null, 0);
                if (length is 0 or > MaxPath)
                {
                    continue;
                }

                var buffer = new char[length + 1];
                if (DragQueryFileW(medium.unionmember, i, buffer, length + 1) == length)
                {
                    var path = new string(buffer, 0, (int)length);
                    if (Path.IsPathFullyQualified(path))
                    {
                        files.Add(path);
                    }
                }
            }

            return new DragPayload(files, null);
        }
        finally
        {
            ReleaseStgMedium(ref medium);
        }
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint DragQueryFileW(nint hDrop, uint iFile, [Out] char[]? lpszFile, uint cch);

    [DllImport("ole32.dll")]
#pragma warning disable SYSLIB1054 // STGMEDIUM marshalling is simplest with the built-in marshaller
    private static extern void ReleaseStgMedium(ref ComTypes.STGMEDIUM pmedium);
#pragma warning restore SYSLIB1054
}

/// <summary>
/// The wheel's OLE drop target. The drag's data object is read ONCE per wheel session (on the first
/// DragEnter) and cached, including a failure — never again per mouse move (decision log, Phase 0
/// finding F3). Only ever answers Copy or None, never Move. Forwards to the Shell drag-image helper so
/// Explorer's drag image stays visible over the wheel.
/// </summary>
public sealed class OleDropTarget : IOleDropTarget
{
    private const int S_OK = 0;
    private const int DROPEFFECT_NONE = 0;
    private const int DROPEFFECT_COPY = 1;

    private readonly IDropSink _sink;
    private readonly Func<ComTypes.IDataObject, DragPayload> _reader;
    private readonly nint _hwnd;
    private readonly IDropTargetHelper? _helper;
    private DragPayload? _cached;

    public OleDropTarget(IDropSink sink, nint hwnd, Func<ComTypes.IDataObject, DragPayload>? reader = null, bool useDragImageHelper = true)
    {
        _sink = sink;
        _hwnd = hwnd;
        _reader = reader ?? FileDropReader.Read;
        _helper = useDragImageHelper ? CreateHelper() : null;
    }

    /// <summary>Raised (once per session) after the payload is read: file count and HRESULT only.</summary>
    public event EventHandler<DragPayload>? PayloadRead;

    /// <summary>Raised when the sink throws. The drag then gets "None" and continues safely.</summary>
    public event EventHandler<Exception>? SinkFailed;

    /// <summary>Call when the wheel opens: the next DragEnter reads the data object afresh.</summary>
    public void BeginSession() => _cached = null;

    public int DragEnter(ComTypes.IDataObject pDataObj, int grfKeyState, PointL pt, ref int pdwEffect)
    {
        var allowed = pdwEffect;
        var payload = Payload(pDataObj);
        pdwEffect = Effect(() => _sink.OnEnter(payload, pt.X, pt.Y), allowed);
        _helper?.DragEnter(_hwnd, pDataObj, ref pt, pdwEffect);
        return S_OK;
    }

    public int DragOver(int grfKeyState, PointL pt, ref int pdwEffect)
    {
        var allowed = pdwEffect;
        pdwEffect = Effect(() => _sink.OnOver(pt.X, pt.Y), allowed);
        _helper?.DragOver(ref pt, pdwEffect);
        return S_OK;
    }

    public int DragLeave()
    {
        try
        {
            _sink.OnLeave();
        }
        catch (Exception ex)
        {
            SinkFailed?.Invoke(this, ex);
        }

        _helper?.DragLeave();
        return S_OK;
    }

    public int Drop(ComTypes.IDataObject pDataObj, int grfKeyState, PointL pt, ref int pdwEffect)
    {
        var allowed = pdwEffect;
        var payload = Payload(pDataObj);
        var feedback = DropFeedback.None;
        try
        {
            feedback = _sink.OnOver(pt.X, pt.Y);
            _sink.OnDrop(payload, pt.X, pt.Y);
        }
        catch (Exception ex)
        {
            SinkFailed?.Invoke(this, ex);
            feedback = DropFeedback.None;
        }

        pdwEffect = ToEffect(feedback, allowed);
        _helper?.Drop(pDataObj, ref pt, pdwEffect);
        return S_OK;
    }

    private DragPayload Payload(ComTypes.IDataObject data)
    {
        if (_cached is null)
        {
            _cached = _reader(data);
            PayloadRead?.Invoke(this, _cached);
        }

        return _cached;
    }

    private int Effect(Func<DropFeedback> query, int allowed)
    {
        try
        {
            return ToEffect(query(), allowed);
        }
        catch (Exception ex)
        {
            SinkFailed?.Invoke(this, ex);
            return DROPEFFECT_NONE;
        }
    }

    // Copy only, and only if the source allows it. Never Move: the source would delete the original.
    private static int ToEffect(DropFeedback feedback, int allowed) =>
        feedback == DropFeedback.Copy ? allowed & DROPEFFECT_COPY : DROPEFFECT_NONE;

    private static IDropTargetHelper? CreateHelper()
    {
        var type = Type.GetTypeFromCLSID(new Guid("4657278A-411B-11D2-839A-00C04FD918D0"), throwOnError: false);
        try
        {
            return type is null ? null : Activator.CreateInstance(type) as IDropTargetHelper;
        }
        catch (COMException)
        {
            return null; // no drag image over the wheel; dropping still works
        }
    }
}

/// <summary>Registers a window as an OLE drop target (the UI thread must be STA with OLE initialised;
/// WPF does that). WPF registers its own drop target on every window it creates (even with
/// AllowDrop = false), so that registration is revoked first and replaced by ours.</summary>
public static partial class DropTargetRegistration
{
    private const int DRAGDROP_E_ALREADYREGISTERED = unchecked((int)0x80040101);

    public static void Register(nint hwnd, IOleDropTarget target)
    {
        var hr = RegisterDragDrop(hwnd, target);
        if (hr == DRAGDROP_E_ALREADYREGISTERED)
        {
            _ = RevokeDragDrop(hwnd);
            hr = RegisterDragDrop(hwnd, target);
        }

        Marshal.ThrowExceptionForHR(hr);
    }

    public static void Revoke(nint hwnd) => _ = RevokeDragDrop(hwnd);

#pragma warning disable SYSLIB1054 // COM interface marshalling needs the built-in marshaller
    [DllImport("ole32.dll")]
    private static extern int RegisterDragDrop(nint hwnd, [MarshalAs(UnmanagedType.Interface)] IOleDropTarget pDropTarget);

    [DllImport("ole32.dll")]
    private static extern int RevokeDragDrop(nint hwnd);
#pragma warning restore SYSLIB1054
}
