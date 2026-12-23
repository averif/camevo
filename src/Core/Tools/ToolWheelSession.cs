using WheelConvt.Core.Formats;
using WheelConvt.Core.Settings;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Tools;

/// <summary>What the user chose on the File tools wheel. <see cref="Preset"/> is null when they chose
/// the tool itself, which means its default (<see cref="ToolDefaults.Resolve"/>). <paramref name="Custom"/>:
/// "Custom…" was chosen; the app asks for the values in a dialog after the drop (T9).</summary>
public sealed record ToolChoice(ToolWheelItem Item, ToolPreset? Preset, bool Custom = false, VideoEdit? Edit = null, AudioEdit? Sound = null, int DataPreset = 0, PdfOptions? Pdf = null)
{
    public bool IsMerge => Item.Operation == DataTool.PdfMerge || Edit?.Tool == VideoTool.Merge || Sound?.Tool == AudioTool.Merge;
    public string? PresetId => Item.Operation != null ? Item.PresetId(DataPreset) : Edit?.Preset.ToString() ?? Sound?.Preset.ToString() ?? Preset?.Id;
}

/// <summary>
/// One opening of the File tools wheel (PHASE2_PLAN.md section 2, option A): tools on the inner ring,
/// the highlighted tool's presets on an outer ring. Pure state; the UI only renders it. Pointer: over a
/// tool highlights it (and shows its ring); over the ring highlights a preset of that tool. Keyboard:
/// Left/Right move between tools, or between presets once in the ring; Up goes out into the ring, Down
/// back in; Enter applies. Index -1 means nothing highlighted.
/// </summary>
public sealed class ToolWheelSession
{
    public WheelSessionState State { get; private set; } = WheelSessionState.Loading;

    public ToolWheelModel? Model { get; private set; }

    public int HighlightedTool { get; private set; } = -1;

    /// <summary>Index into the highlighted tool's choices (presets, then "Custom…"), or -1 (the tool
    /// itself).</summary>
    public int HighlightedPreset { get; private set; } = -1;

    public int ToolCount => Model?.Items.Count ?? 0;

    public ToolWheelItem? HighlightedItem => HighlightedTool >= 0 && HighlightedTool < ToolCount ? Model!.Items[HighlightedTool] : null;

    public ToolPreset? HighlightedPresetValue =>
        HighlightedItem is { Video: null, Audio: null } item && HighlightedPreset >= 0 && HighlightedPreset < item.Presets.Count ? item.Presets[HighlightedPreset] : null;

    public bool AcceptsDrop => State == WheelSessionState.Ready && ToolCount > 0;

    public void SetModel(ToolWheelModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (State is WheelSessionState.Closed or WheelSessionState.Applied)
        {
            return;
        }

        Model = model;
        HighlightedTool = -1;
        HighlightedPreset = -1;
        State = WheelSessionState.Ready;
    }

    /// <summary>Pointer over tool <paramref name="index"/> (-1: hub or outside, which clears the
    /// highlight).</summary>
    public void HoverTool(int index)
    {
        if (State != WheelSessionState.Ready)
        {
            return;
        }

        HighlightedTool = index >= 0 && index < ToolCount ? index : -1;
        HighlightedPreset = -1;
    }

    /// <summary>Pointer over preset <paramref name="index"/> of the highlighted tool's ring. The tool
    /// stays highlighted: the ring belongs to it.</summary>
    public void HoverPreset(int index)
    {
        if (State == WheelSessionState.Ready && HighlightedItem is { } item)
        {
            HighlightedPreset = index >= 0 && index < item.ChoiceCount ? index : -1;
        }
    }

    /// <summary>Applies a pointer hit from <see cref="ToolWheelLayout.HitTest"/>.</summary>
    public void ApplyHit(ToolHit hit)
    {
        switch (hit.Kind)
        {
            case ToolHitKind.Clear:
                HoverTool(-1);
                break;
            case ToolHitKind.Tool when hit.Index != HighlightedTool || HighlightedPreset >= 0:
                HoverTool(hit.Index);
                break;
            case ToolHitKind.Preset:
                HoverPreset(hit.Index);
                break;
            case ToolHitKind.KeepTool:
                HoverPreset(-1);
                break;
        }
    }

    /// <summary>Left/Right: the next tool, or the next preset once in the ring, wrapping around.</summary>
    public void Navigate(int step)
    {
        if (State != WheelSessionState.Ready || ToolCount == 0 || step == 0)
        {
            return;
        }

        if (HighlightedPreset >= 0 && HighlightedItem is { } item)
        {
            HighlightedPreset = Wrap(HighlightedPreset + step, item.ChoiceCount);
            return;
        }

        HighlightedTool = HighlightedTool < 0 ? (step > 0 ? 0 : ToolCount - 1) : Wrap(HighlightedTool + step, ToolCount);
    }

    /// <summary>Up (<paramref name="outward"/>): into the highlighted tool's preset ring, on its default
    /// preset. Down: back to the tool.</summary>
    public void Ring(bool outward)
    {
        if (State != WheelSessionState.Ready || HighlightedItem is not { } item)
        {
            return;
        }

        if (!outward)
        {
            HighlightedPreset = -1;
        }
        else if (HighlightedPreset < 0 && item.ChoiceCount > 0)
        {
            HighlightedPreset = Enumerable.Range(0, item.ChoiceCount)
                .FirstOrDefault(i => !item.IsCustom(i) && item.PresetId(i) == item.DefaultPresetId);
        }
    }

    /// <summary>Enter, or a drop: the choice to run, or null if nothing is highlighted.</summary>
    public ToolChoice? Apply()
    {
        if (!AcceptsDrop || HighlightedItem is not { } item)
        {
            return null;
        }

        State = WheelSessionState.Applied;
        if (item.Operation != null)
        {
            return new ToolChoice(item, null, Custom: item.Operation is DataTool.PdfExtract or DataTool.PdfSecurity or DataTool.PdfRotate, DataPreset: Math.Max(0, HighlightedPreset));
        }

        if (item.Audio is { } audio)
        {
            return new ToolChoice(item, null, Sound: new AudioEdit(audio.Tool, audio.Presets[Math.Max(0, HighlightedPreset)]));
        }

        if (item.Video is { } video)
        {
            return new ToolChoice(item, null, Edit: new VideoEdit(video.Tool, video.Presets[Math.Max(0, HighlightedPreset)]));
        }

        return new ToolChoice(item, HighlightedPresetValue, item.IsCustom(HighlightedPreset));
    }

    public void Close() => State = WheelSessionState.Closed;

    private static int Wrap(int value, int count) => ((value % count) + count) % count;
}

/// <summary>Turns a wheel choice into the parameters to run (PHASE2_PLAN.md section 8): a preset is
/// used as it is; the tool itself means Compress at the Settings level, Combine at the Settings page
/// size, and every other tool its declared default preset.</summary>
public static class ToolDefaults
{
    public static ToolParameters Resolve(ToolChoice choice, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(settings);
        if (choice.Preset is { } preset)
        {
            return preset.Parameters;
        }

        return choice.Item.Tool switch
        {
            ImageToolId.Compress => CompressParameters.Level(settings.CompressDefault),
            ImageToolId.Combine => new CombineParameters(settings.CombinePageSize),
            _ => choice.Item.Presets.First(p => p.Id == choice.Item.DefaultPresetId).Parameters,
        };
    }
}
