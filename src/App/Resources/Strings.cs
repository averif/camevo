using System.Globalization;
using System.Resources;

namespace WheelConvt.App.Resources;

/// <summary>User-facing text from Strings.resx (one property per key, for code and {x:Static} in XAML).</summary>
public static class Strings
{
    private static readonly ResourceManager Resources = new("WheelConvt.App.Resources.Strings", typeof(Strings).Assembly);

    public static string ActionOne => Get("ActionOne");
    public static string ActionMany => Get("ActionMany");
    public static string ActionsName => Get("ActionsName");
    public static string SettingsActionsKey => Get("SettingsActionsKey");
    public static string SettingsKeyAlt => Get("SettingsKeyAlt");
    public static string CopyDestination => Get("CopyDestination");
    public static string MoveDestination => Get("MoveDestination");
    public static string MoveConfirm => Get("MoveConfirm");
    public static string ActionFailed => Get("ActionFailed");
    public static string ActionPartial => Get("ActionPartial");
    public static string ActionDone => Get("ActionDone");
    public static string ActionInvalid => Get("ActionInvalid");
    public static string PathCopied => Get("PathCopied");
    public static string ShelfTitle => Get("ShelfTitle");
    public static string ShelfHelp => Get("ShelfHelp");
    public static string ShelfRemove => Get("ShelfRemove");
    public static string ShelfEmpty => Get("ShelfEmpty");
    public static string ShareTitle => Get("ShareTitle");
    public static string ShareHelp => Get("ShareHelp");
    public static string ShareFailed => Get("ShareFailed");
    public static string ShareOpen => Get("ShareOpen");
    public static string DismissAction => Get("DismissAction");
    public static string ActionBusy => Get("ActionBusy");
    public static string TerminalHelp => Get("TerminalHelp");
    public static string ShareCount => Get("ShareCount");

    public static string AppName => Get("AppName");

    public static string AlreadyRunning => Get("AlreadyRunning");

    public static string StartupFailed => Get("StartupFailed");

    public static string WheelName => Get("WheelName");

    public static string ToolsWheelName => Get("ToolsWheelName");

    public static string WheelPresetItemName => Get("WheelPresetItemName");

    public static string WheelWorking => Get("WheelWorking");

    public static string NotifyToolDoneOne => Get("NotifyToolDoneOne");

    public static string NotifyToolDoneMany => Get("NotifyToolDoneMany");

    public static string NotifyCombined => Get("NotifyCombined");

    public static string NotifyNothingChanged => Get("NotifyNothingChanged");

    public static string SettingsToolsGroup => Get("SettingsToolsGroup");

    public static string SettingsToolsKey => Get("SettingsToolsKey");

    public static string SettingsCompressDefault => Get("SettingsCompressDefault");

    public static string SettingsCombinePage => Get("SettingsCombinePage");

    public static string SettingsKeysClash => Get("SettingsKeysClash");

    public static string WheelLoading => Get("WheelLoading");

    public static string WheelConverting => Get("WheelConverting");

    public static string WheelItemName => Get("WheelItemName");

    public static string WheelFileCount => Get("WheelFileCount");

    public static string WheelOneFile => Get("WheelOneFile");

    public static string TrayPlan => Get("TrayPlan");
    public static string PlanLimit => Get("PlanLimit");
    public static string PlanStorageError => Get("PlanStorageError");
    public static string PlanPreview => Get("PlanPreview");
    public static string PlanFree => Get("PlanFree");
    public static string PlanPro => Get("PlanPro");
    public static string PlanRules => Get("PlanRules");
    public static string PlanBuy => Get("PlanBuy");
    public static string PlanRestore => Get("PlanRestore");
    public static string PlanUpdate => Get("PlanUpdate");
    public static string PlanUnavailable => Get("PlanUnavailable");
    public static string PlanPending => Get("PlanPending");
    public static string PlanCancelled => Get("PlanCancelled");
    public static string PlanRestored => Get("PlanRestored");
    public static string PlanLoading => Get("PlanLoading");
    public static string PlanPrivacy => Get("PlanPrivacy");
    public static string PlanTerms => Get("PlanTerms");
    public static string PlanRefunds => Get("PlanRefunds");
    public static string PlanOpenError => Get("PlanOpenError");
    public static string PlanStartup => Get("PlanStartup");
    public static string PlanPreviewInfo => Get("PlanPreviewInfo");
    public static string TraySettings => Get("TraySettings");

    public static string TrayHelp => Get("TrayHelp");

    public static string TrayUndo => Get("TrayUndo");

    public static string TrayCancel => Get("TrayCancel");

    public static string TrayQuit => Get("TrayQuit");

    public static string TrayTooltip => Get("TrayTooltip");

    public static string NotifyConverting => Get("NotifyConverting");

    public static string NotifyDoneOne => Get("NotifyDoneOne");

    public static string NotifyDoneMany => Get("NotifyDoneMany");

    public static string NotifySkipped => Get("NotifySkipped");

    public static string NotifyFailed => Get("NotifyFailed");

    public static string NotifyCancelled => Get("NotifyCancelled");

    public static string NotifyNothingConverted => Get("NotifyNothingConverted");

    public static string NotifyShowInFolder => Get("NotifyShowInFolder");

    public static string NotifyUndo => Get("NotifyUndo");

    public static string NotifyCancel => Get("NotifyCancel");

    public static string NotifyClose => Get("NotifyClose");

    public static string NotifyUndone => Get("NotifyUndone");

    public static string NotifyUndoPartial => Get("NotifyUndoPartial");

    public static string SettingsTitle => Get("SettingsTitle");

    public static string SettingsWheelKey => Get("SettingsWheelKey");

    public static string SettingsKeyShift => Get("SettingsKeyShift");

    public static string SettingsKeyCtrl => Get("SettingsKeyCtrl");

    public static string SettingsOutput => Get("SettingsOutput");

    public static string SettingsNextToOriginal => Get("SettingsNextToOriginal");

    public static string SettingsInFolder => Get("SettingsInFolder");

    public static string SettingsBrowse => Get("SettingsBrowse");

    public static string SettingsQuality => Get("SettingsQuality");

    public static string SettingsJpegQuality => Get("SettingsJpegQuality");

    public static string SettingsWebpQuality => Get("SettingsWebpQuality");

    public static string SettingsWebpLossless => Get("SettingsWebpLossless");

    public static string SettingsAvifQuality => Get("SettingsAvifQuality");

    public static string SettingsAvifSpeed => Get("SettingsAvifSpeed");

    public static string SettingsSpeedBest => Get("SettingsSpeedBest");

    public static string SettingsSpeedBalanced => Get("SettingsSpeedBalanced");

    public static string SettingsSpeedFast => Get("SettingsSpeedFast");

    public static string SettingsPngLevel => Get("SettingsPngLevel");

    public static string SettingsTiffCompression => Get("SettingsTiffCompression");

    public static string SettingsPdf => Get("SettingsPdf");

    public static string SettingsPdfLossless => Get("SettingsPdfLossless");

    public static string SettingsPdfSmaller => Get("SettingsPdfSmaller");

    public static string SettingsMetadata => Get("SettingsMetadata");

    public static string SettingsKeepMetadata => Get("SettingsKeepMetadata");

    public static string SettingsRemoveLocation => Get("SettingsRemoveLocation");

    public static string SettingsKeepProfile => Get("SettingsKeepProfile");

    public static string SettingsJpegBackground => Get("SettingsJpegBackground");

    public static string SettingsSvgSize => Get("SettingsSvgSize");

    public static string SettingsGeneral => Get("SettingsGeneral");

    public static string SettingsStartWithWindows => Get("SettingsStartWithWindows");

    public static string SettingsDebugLogging => Get("SettingsDebugLogging");

    public static string SettingsPrivacy => Get("SettingsPrivacy");

    public static string SettingsSave => Get("SettingsSave");

    public static string SettingsCancel => Get("SettingsCancel");

    public static string SettingsInvalid => Get("SettingsInvalid");

    public static string HelpTitle => Get("HelpTitle");

    public static string HelpText => Get("HelpText");

    public static string CustomOk => Get("CustomOk");

    public static string ResizeTitle => Get("ResizeTitle");

    public static string ResizePercent => Get("ResizePercent");

    public static string ResizeLongEdge => Get("ResizeLongEdge");

    public static string ResizeBox => Get("ResizeBox");

    public static string ResizeWidth => Get("ResizeWidth");

    public static string ResizeHeight => Get("ResizeHeight");

    public static string ResizeKeepAspect => Get("ResizeKeepAspect");

    public static string ResizeKeepAspectHelp => Get("ResizeKeepAspectHelp");

    public static string UnitPercent => Get("UnitPercent");

    public static string UnitPixels => Get("UnitPixels");

    public static string CompressTitle => Get("CompressTitle");

    public static string CompressTarget => Get("CompressTarget");

    public static string UnitKilobytes => Get("UnitKilobytes");

    public static string UnitMegabytes => Get("UnitMegabytes");

    public static string CombineTitle => Get("CombineTitle");

    public static string CombinePageSize => Get("CombinePageSize");

    public static string PdfMerge => Get("PdfMerge");
    public static string PdfOrder => Get("PdfOrder");
    public static string PdfPages => Get("PdfPages");
    public static string PdfAll => Get("PdfAll");
    public static string PdfNew => Get("PdfNew");
    public static string PdfOwner => Get("PdfOwner");
    public static string PdfRepeat => Get("PdfRepeat");
    public static string PdfInvalid => Get("PdfInvalid");
    public static string PdfMissing => Get("PdfMissing");
    public static string PdfEmpty => Get("PdfEmpty");
    public static string AudioMergeTitle => Get("AudioMergeTitle");

    public static string AudioMergeOrder => Get("AudioMergeOrder");

    public static string AudioMergeHelp => Get("AudioMergeHelp");

    public static string NotifyAudioMerged => Get("NotifyAudioMerged");

    public static string MergeTitle => Get("MergeTitle");

    public static string MergeOrder => Get("MergeOrder");

    public static string MergeHelp => Get("MergeHelp");

    public static string NotifyCheckingClips => Get("NotifyCheckingClips");

    public static string NotifyMerging => Get("NotifyMerging");

    public static string NotifyMerged => Get("NotifyMerged");

    public static string CombineOrder => Get("CombineOrder");

    public static string CombineMoveUp => Get("CombineMoveUp");

    public static string CombineMoveDown => Get("CombineMoveDown");

    public static string CombineOrderHelp => Get("CombineOrderHelp");

    public static string CropTitle => Get("CropTitle");

    public static string CropLoading => Get("CropLoading");

    public static string CropFailed => Get("CropFailed");

    public static string CropShape => Get("CropShape");

    public static string CropFree => Get("CropFree");

    public static string CropX => Get("CropX");

    public static string CropY => Get("CropY");

    public static string CropWidth => Get("CropWidth");

    public static string CropHeight => Get("CropHeight");

    public static string CropArea => Get("CropArea");

    public static string CropHelp => Get("CropHelp");

    public static string CropSize => Get("CropSize");

    public static string CropWholeImage => Get("CropWholeImage");

    public static string CropNotANumber => Get("CropNotANumber");

    public static string SettingsHotkeyGroup => Get("SettingsHotkeyGroup");

    public static string SettingsHotkeyEnabled => Get("SettingsHotkeyEnabled");

    public static string SettingsHotkeyBox => Get("SettingsHotkeyBox");

    public static string SettingsHotkeyHelp => Get("SettingsHotkeyHelp");

    public static string SettingsHotkeyTaken => Get("SettingsHotkeyTaken");

    public static string SettingsHotkeyUnreadable => Get("SettingsHotkeyUnreadable");

    public static string NotifyHotkeyTaken => Get("NotifyHotkeyTaken");

    public static string NotifyHotkeyFallback => Get("NotifyHotkeyFallback");

    public static string Format(string template, params object[] args) => string.Format(CultureInfo.CurrentCulture, template, args);

    private static string Get(string key) =>
        Resources.GetString(key, CultureInfo.CurrentUICulture) ?? throw new InvalidOperationException($"Missing string '{key}'.");
}
