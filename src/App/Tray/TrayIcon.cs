using System.Drawing;
using WheelConvt.App.Resources;
using Forms = System.Windows.Forms;

namespace WheelConvt.App.Tray;

/// <summary>Notification-area icon and menu (Windows Forms NotifyIcon, part of the .NET desktop
/// runtime). The menu is reachable by keyboard (Win+B, arrows, Enter).</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Icon _image;

    public TrayIcon(string tooltip, Action settings, Action help, Action undo, Func<bool> canUndo, Action cancel, Action quit, Action? plan = null)
    {
        _image = new Icon(typeof(TrayIcon), "Camevo.ico");
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(Strings.TraySettings, null, (_, _) => settings());
        if (plan != null)
        {
            menu.Items.Add(Strings.TrayPlan, null, (_, _) => plan());
        }
        menu.Items.Add(Strings.TrayHelp, null, (_, _) => help());
        menu.Items.Add(new Forms.ToolStripSeparator());
        var undoItem = menu.Items.Add(Strings.TrayUndo, null, (_, _) => undo());
        menu.Items.Add(Strings.TrayCancel, null, (_, _) => cancel());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(Strings.TrayQuit, null, (_, _) => quit());

        // Undo stays available after the notification has closed; greyed out when there is nothing
        // to undo (nothing converted yet, already undone, or a batch is running).
        menu.Opening += (_, _) => undoItem.Enabled = canUndo();
        _icon = new Forms.NotifyIcon
        {
            Icon = _image,
            Text = tooltip.Length > 63 ? tooltip[..63] : tooltip, // NotifyIcon limit
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => settings();
    }

    public void SetTooltip(string text) => _icon.Text = text.Length > 63 ? text[..63] : text;

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
        _image.Dispose();
    }
}
