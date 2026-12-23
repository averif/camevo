using System.Drawing;
using System.Drawing.Drawing2D;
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
        _image = DrawIcon();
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

    /// <summary>Our own mark: a ring split into six segments around a dot. Drawn at run time.</summary>
    private static Icon DrawIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var segment = new Pen(Color.FromArgb(255, 43, 140, 126), 6f);
            for (var i = 0; i < 6; i++)
            {
                g.DrawArc(segment, 4, 4, 24, 24, (i * 60) + 5, 50);
            }

            using var dot = new SolidBrush(Color.FromArgb(255, 28, 38, 51));
            g.FillEllipse(dot, 12, 12, 8, 8);
        }

        var handle = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(handle).Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
#pragma warning disable SYSLIB1054 // single trivial call
    private static extern bool DestroyIcon(nint handle);
#pragma warning restore SYSLIB1054
}
