using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace WheelConvt.Native.Shell;

// Linked by the desktop app, which targets the Windows SDK projection.
internal sealed class DesktopShare : IDisposable
{
    [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataTransferManagerInterop
    {
        nint GetForWindow(nint window, in Guid iid);
        void ShowShareUIForWindow(nint window);
    }

    private readonly IDataTransferManagerInterop _interop;
    private readonly DataTransferManager _manager;
    private readonly nint _window;
    private IStorageItem[] _selection = [];
    private string _title = "";

    public DesktopShare(nint window)
    {
        _window = window;
        _interop = DataTransferManager.As<IDataTransferManagerInterop>();
        var id = new Guid("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C");
        var pointer = _interop.GetForWindow(window, id);
        try
        {
            _manager = WinRT.MarshalInterface<DataTransferManager>.FromAbi(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }
        _manager.DataRequested += Requested;
    }

    public async Task ShowAsync(string[] paths, string title, CancellationToken ct)
    {
        var items = new List<IStorageItem>();
        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(path))
            {
                items.Add(await StorageFolder.GetFolderFromPathAsync(path));
            }
            else
            {
                items.Add(await StorageFile.GetFileFromPathAsync(path));
            }
        }
        ct.ThrowIfCancellationRequested();
        _selection = items.ToArray();
        _title = title;
        _interop.ShowShareUIForWindow(_window);
    }

    private void Requested(DataTransferManager sender, DataRequestedEventArgs args)
    {
        args.Request.Data.Properties.Title = _title;
        args.Request.Data.SetStorageItems(_selection, true);
    }

    public void Dispose()
    {
        _manager.DataRequested -= Requested;
        _selection = [];
    }
}
