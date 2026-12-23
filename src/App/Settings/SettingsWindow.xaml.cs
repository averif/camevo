using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WheelConvt.App.Resources;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Settings;
using WheelConvt.Core.Tools;
using WheelConvt.Native.Shell;

namespace WheelConvt.App.Settings;

/// <summary>Edits a copy of <see cref="AppSettings"/>. On Save the result is in <see cref="Result"/>.
/// Invalid entries are highlighted and announced; nothing is saved until all are valid.</summary>
internal sealed partial class SettingsWindow : Window
{
    private readonly AppSettings _original;
    private readonly Func<Hotkey, HotkeyRegistration>? _probeHotkey;

    /// <param name="probeHotkey">Says whether a shortcut is free (the app's own counts as free); null
    /// skips that check (test host).</param>
    public SettingsWindow(AppSettings settings, Func<Hotkey, HotkeyRegistration>? probeHotkey = null)
    {
        InitializeComponent();
        _original = settings;
        _probeHotkey = probeHotkey;

        // Labels come from the tool labels in Core (same text as on the wheel), in enum order.
        foreach (var level in Enum.GetValues<CompressLevel>())
        {
            CompressDefault.Items.Add(ToolLabels.For(CompressParameters.Level(level)));
        }

        foreach (var page in Enum.GetValues<PdfPageSize>())
        {
            CombinePage.Items.Add(ToolLabels.For(new CombineParameters(page)));
        }

        Load(settings);
    }

    public AppSettings? Result { get; private set; }

    private void Load(AppSettings s)
    {
        var c = s.Conversion;
        (s.WheelKey == ModifierKey.Alt ? KeyAlt : s.WheelKey == ModifierKey.Ctrl ? KeyCtrl : KeyShift).IsChecked = true;
        (s.ActionsWheelKey == ModifierKey.Ctrl ? ActionsKeyCtrl : s.ActionsWheelKey == ModifierKey.Shift ? ActionsKeyShift : ActionsKeyAlt).IsChecked = true;
        (s.ToolsWheelKey == ModifierKey.Alt ? ToolsKeyAlt : s.ToolsWheelKey == ModifierKey.Ctrl ? ToolsKeyCtrl : ToolsKeyShift).IsChecked = true;
        CompressDefault.SelectedIndex = (int)s.CompressDefault;
        CombinePage.SelectedIndex = (int)s.CombinePageSize;
        (s.OutputLocation == OutputLocation.ChosenFolder ? InFolder : NextToOriginal).IsChecked = true;
        FolderBox.Text = s.OutputFolder ?? string.Empty;
        JpegQuality.Text = c.JpegQuality.ToString(CultureInfo.CurrentCulture);
        WebpQuality.Text = c.WebPQuality.ToString(CultureInfo.CurrentCulture);
        WebpLossless.IsChecked = c.WebPLossless;
        AvifQuality.Text = c.AvifQuality.ToString(CultureInfo.CurrentCulture);
        AvifSpeed.SelectedIndex = (int)c.AvifSpeed;
        PngLevel.Text = c.PngCompressionLevel.ToString(CultureInfo.CurrentCulture);
        TiffCompression.SelectedIndex = (int)c.TiffCompression;
        PdfMode.SelectedIndex = (int)c.PdfImageMode;
        SvgSize.Text = c.SvgLongSide.ToString(CultureInfo.CurrentCulture);
        KeepMetadata.IsChecked = c.KeepMetadata;
        RemoveLocation.IsChecked = c.RemoveLocation;
        KeepProfile.IsChecked = c.ColorHandling == ColorHandling.KeepOriginalProfile;
        JpegBackground.Text = $"#{c.JpegBackground.R:X2}{c.JpegBackground.G:X2}{c.JpegBackground.B:X2}";
        HotkeyEnabled.IsChecked = s.SelectionHotkey.Enabled;
        HotkeyBox.Text = s.SelectionHotkey.Keys.ToString();
        StartWithWindows.IsChecked = s.StartWithWindows;
        DebugLogging.IsChecked = s.DebugLogging;
    }

    /// <summary>The shortcut box records the keys pressed while Ctrl or Alt is held (Alt combinations
    /// arrive as system keys); other typing is left alone, so the text can also be typed.</summary>
    private void OnHotkeyKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        var mods = (modifiers.HasFlag(ModifierKeys.Control) ? HotkeyModifiers.Ctrl : 0)
            | (modifiers.HasFlag(ModifierKeys.Alt) ? HotkeyModifiers.Alt : 0)
            | (modifiers.HasFlag(ModifierKeys.Shift) ? HotkeyModifiers.Shift : 0);
        HotkeyBox.Text = new Hotkey(mods, KeyInterop.VirtualKeyFromKey(key)).ToString();
        e.Handled = true;
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Multiselect = false };
        if (Directory.Exists(FolderBox.Text))
        {
            dialog.InitialDirectory = FolderBox.Text;
        }

        if (dialog.ShowDialog(this) == true)
        {
            FolderBox.Text = dialog.FolderName;
            InFolder.IsChecked = true;
        }
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var errors = new List<Control>();
        int Number(TextBox box, int min, int max)
        {
            if (int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var v) && v >= min && v <= max)
            {
                box.ClearValue(BorderBrushProperty);
                return v;
            }

            box.BorderBrush = Brushes.Firebrick;
            errors.Add(box);
            return min;
        }

        var jpeg = Number(JpegQuality, 1, 100);
        var webp = Number(WebpQuality, 1, 100);
        var avif = Number(AvifQuality, 1, 100);
        var png = Number(PngLevel, 0, 9);
        var svg = Number(SvgSize, 256, 16384);
        var background = ParseColor(JpegBackground.Text);
        if (background is null)
        {
            JpegBackground.BorderBrush = Brushes.Firebrick;
            errors.Add(JpegBackground);
        }

        var useFolder = InFolder.IsChecked == true;
        if (useFolder && !Directory.Exists(FolderBox.Text))
        {
            FolderBox.BorderBrush = Brushes.Firebrick;
            errors.Add(FolderBox);
        }

        var wheelKey = KeyAlt.IsChecked == true ? ModifierKey.Alt : KeyCtrl.IsChecked == true ? ModifierKey.Ctrl : ModifierKey.Shift;
        var actionsKey = ActionsKeyCtrl.IsChecked == true ? ModifierKey.Ctrl : ActionsKeyShift.IsChecked == true ? ModifierKey.Shift : ModifierKey.Alt;
        var toolsKey = ToolsKeyAlt.IsChecked == true ? ModifierKey.Alt : ToolsKeyCtrl.IsChecked == true ? ModifierKey.Ctrl : ModifierKey.Shift;
        if (errors.Count == 0 && (wheelKey == toolsKey || actionsKey == wheelKey || actionsKey == toolsKey))
        {
            // Never two wheels on one key (Phase 2 plan, Q4): refuse rather than silently change it.
            ValidationText.Text = Strings.SettingsKeysClash;
            (wheelKey != toolsKey ? ActionsKeyAlt : toolsKey == ModifierKey.Alt ? ToolsKeyAlt : toolsKey == ModifierKey.Ctrl ? ToolsKeyCtrl : ToolsKeyShift).Focus();
            return;
        }

        if (errors.Count > 0)
        {
            ValidationText.Text = Strings.SettingsInvalid;
            errors[0].Focus();
            return;
        }

        // The selection shortcut (T10 decision B): readable, allowed, and not used by another app.
        var hotkeyOn = HotkeyEnabled.IsChecked == true;
        var hotkey = _original.SelectionHotkey.Keys;
        if (hotkeyOn || HotkeyBox.Text.Trim() != hotkey.ToString())
        {
            string? problem = null;
            if (!Hotkey.TryParse(HotkeyBox.Text, out hotkey))
            {
                problem = Strings.SettingsHotkeyUnreadable;
            }
            else if (hotkey.Validate() is var error and not HotkeyError.None)
            {
                problem = HotkeyPlan.Message(error);
            }
            else if (hotkeyOn && _probeHotkey?.Invoke(hotkey) == HotkeyRegistration.Taken)
            {
                problem = Strings.SettingsHotkeyTaken;
            }

            if (problem is not null)
            {
                ValidationText.Text = problem;
                HotkeyBox.BorderBrush = Brushes.Firebrick;
                HotkeyBox.Focus();
                return;
            }

            HotkeyBox.ClearValue(BorderBrushProperty);
        }

        Result = (_original with
        {
            WheelKey = wheelKey,
            ToolsWheelKey = toolsKey,
            ActionsWheelKey = actionsKey,
            CompressDefault = (CompressLevel)Math.Max(0, CompressDefault.SelectedIndex),
            CombinePageSize = (PdfPageSize)Math.Max(0, CombinePage.SelectedIndex),
            OutputLocation = useFolder ? OutputLocation.ChosenFolder : OutputLocation.NextToOriginal,
            OutputFolder = useFolder ? FolderBox.Text : _original.OutputFolder,
            SelectionHotkey = new SelectionHotkeySetting(hotkeyOn, hotkey),
            StartWithWindows = StartWithWindows.IsChecked == true,
            DebugLogging = DebugLogging.IsChecked == true,
            Conversion = _original.Conversion with
            {
                JpegQuality = jpeg,
                WebPQuality = webp,
                WebPLossless = WebpLossless.IsChecked == true,
                AvifQuality = avif,
                AvifSpeed = (AvifSpeed)Math.Max(0, AvifSpeed.SelectedIndex),
                PngCompressionLevel = png,
                TiffCompression = (TiffCompression)Math.Max(0, TiffCompression.SelectedIndex),
                PdfImageMode = (PdfImageMode)Math.Max(0, PdfMode.SelectedIndex),
                SvgLongSide = svg,
                KeepMetadata = KeepMetadata.IsChecked == true,
                RemoveLocation = RemoveLocation.IsChecked == true,
                ColorHandling = KeepProfile.IsChecked == true ? ColorHandling.KeepOriginalProfile : ColorHandling.ConvertToSrgb,
                JpegBackground = background!.Value,
            },
        }).Normalized();
        DialogResult = true;
    }

    internal static RgbColor? ParseColor(string text)
    {
        var t = text.Trim().TrimStart('#');
        return t.Length == 6 && uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)
            ? new RgbColor((byte)(v >> 16), (byte)(v >> 8), (byte)v)
            : null;
    }
}
