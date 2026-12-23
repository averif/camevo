using WheelConvt.Core.Formats;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Tools;

/// <summary>A File tools wheel segment: <see cref="Tool"/> applies to <see cref="FileIndexes"/>, with its
/// preset ring. <see cref="CustomAvailable"/> is false when "Custom…" needs a single file.</summary>
public sealed record ToolWheelItem(
    ImageToolId? Tool,
    IReadOnlyList<int> FileIndexes,
    IReadOnlyList<SkippedFile> Skipped,
    IReadOnlyList<ToolPreset> Presets,
    string DefaultPresetId,
    bool CustomAvailable,
    VideoToolDeclaration? Video = null,
    AudioToolDeclaration? Audio = null,
    DataTool? Operation = null)
{
    /// <summary>Choices on the ring: the presets, then "Custom…" (index <see cref="Presets"/>.Count) when
    /// available.</summary>
    public int ChoiceCount => Operation is { } op ? op.Count() : Video?.Presets.Count ?? Audio?.Presets.Count ?? Presets.Count + (CustomAvailable ? 1 : 0);

    public string Id => Operation is { } op ? op.ToString() : Audio is { } audio ? $"Audio{audio.Tool}" : Video is { } video ? $"Video{video.Tool}" : Tool!.Value.ToString();
    public string Label => Operation?.Label() ?? Audio?.Label ?? Video?.Label ?? ToolLabels.For(Tool!.Value);
    public string PresetLabel(int index) => Operation?.Preset(index) ?? Audio?.PresetLabel(index) ?? Video?.PresetLabel(index) ?? ToolLabels.For(Presets[index].Parameters);
    public string PresetId(int index) => Operation is { } op ? $"{op}{index}" : Audio?.Presets[index].ToString() ?? Video?.Presets[index].ToString() ?? Presets[index].Id;

    public bool IsCustom(int choice) => CustomAvailable && choice == Presets.Count;
}

public sealed record ToolWheelModel(IReadOnlyList<ToolWheelItem> Items, WheelMessage Message, IReadOnlyList<SkippedFile> Unsupported)
{
    /// <summary>
    /// Builds the File tools wheel for a selection, with the same rules as the Conversions wheel: a
    /// tool is offered if every eligible file is one of its inputs and the file count fits; folders
    /// and unsupported files are skipped and reported. Image tools come from the catalog.
    /// Audio and video tools use the corresponding media declarations.
    /// </summary>
    public static ToolWheelModel Build(IReadOnlyList<SelectedFile> files, ToolCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(catalog);
        if (files.Count == 0)
        {
            return new ToolWheelModel([], WheelMessage.NoFilesInDrag, []);
        }

        var model = BaseTools(files, catalog);
        var pack = Enumerable.Range(0, files.Count).Where(i => files[i].CanPack && !files[i].IsDirectory).ToList();
        var selected = Enumerable.Range(0, files.Count).Where(i => files[i].Data != DataFormat.Unknown && !files[i].IsDirectory).ToList();
        if (selected.Count == 0 && pack.Count == 0)
        {
            return model;
        }

        var items = selected.Count == 0 ? model.Items.ToList() : new List<ToolWheelItem>();
        void Add(DataTool op, List<int> indexes)
        {
            var others = Enumerable.Range(0, files.Count).Except(indexes)
                .Select(i => new SkippedFile(i, files[i].IsDirectory ? SkipReason.Folder : SkipReason.UnsupportedFormat)).ToList();
            items.Add(new ToolWheelItem(null, indexes, others, [], $"{op}0", false, Operation: op));
        }

        if (selected.Count > 0 && !files.Any(f => f.Audio != null || f.Video != null || f.Detection.Format != null))
        {
            if (selected.All(i => files[i].Data == DataFormat.Pdf))
            {
                Add(DataTool.PdfCompress, selected);
                Add(DataTool.PdfSplit, selected);
                if (selected.Count is >= 2 and <= 64)
                {
                    Add(DataTool.PdfMerge, selected);
                }
                Add(DataTool.PdfExtract, selected);
                Add(DataTool.PdfRotate, selected);
                Add(DataTool.PdfSecurity, selected);
            }

            if (selected.All(i => files[i].Data.Archive()))
            {
                Add(DataTool.Extract, selected);
            }

            if (selected.All(i => files[i].Data.Subtitle()))
            {
                Add(DataTool.Shift, selected);
            }
        }

        if (pack.Count is > 0 and <= DataFormats.MaxEntries)
        {
            Add(DataTool.Pack, pack);
        }

        return new ToolWheelModel(items, items.Count == 0 ? WheelMessage.NoCommonTarget : WheelMessage.None,
            items.Count == 0 ? model.Unsupported : items[0].Skipped);
    }

    private static ToolWheelModel BaseTools(IReadOnlyList<SelectedFile> files, ToolCatalog catalog)
    {
        var anyInput = catalog.Tools.SelectMany(t => t.Inputs).ToHashSet();
        var unsupported = new List<SkippedFile>();
        var eligible = new List<(int Index, ImageFormat Format)>();
        for (var i = 0; i < files.Count; i++)
        {
            var f = files[i];
            SkipReason? reason = f.IsDirectory ? SkipReason.Folder : f.Detection.Outcome switch
            {
                DetectionOutcome.Empty => SkipReason.EmptyFile,
                DetectionOutcome.Unrecognized => SkipReason.Unrecognized,
                DetectionOutcome.Recognized when f.Detection.Format is { } fmt && anyInput.Contains(fmt) => null,
                _ => SkipReason.UnsupportedFormat,
            };
            if (reason is { } r)
            {
                unsupported.Add(new SkippedFile(i, r));
            }
            else
            {
                eligible.Add((i, f.Detection.Format!.Value));
            }
        }

        var videos = unsupported.Where(s => !files[s.Index].IsDirectory && files[s.Index].Video.HasValue).Select(s => s.Index).ToHashSet();
        if (videos.Count > 0)
        {
            if (eligible.Count > 0 || files.Any(f => f.Video is null && f.Audio is not null))
            {
                return new ToolWheelModel([], WheelMessage.NoCommonTarget, []);
            }

            var others = unsupported.Where(s => !videos.Contains(s.Index)).ToList();
            var edits = new List<ToolWheelItem>();
            foreach (var declaration in VideoTools.All)
            {
                if (declaration.Tool == VideoTool.Merge && videos.Count is < 2 or > VideoTools.MaxMergeClips)
                {
                    continue;
                }

                var indexes = videos.Where(i => declaration.Tool != VideoTool.RemoveAudio || files[i].Audio is not null).Order().ToList();
                if (indexes.Count > 0)
                {
                    var silent = videos.Except(indexes).Select(i => new SkippedFile(i, SkipReason.NoAudioTrack));
                    edits.Add(new ToolWheelItem(null, indexes, [.. others, .. silent], [], declaration.Presets[0].ToString(), false, declaration));
                }
            }

            return new ToolWheelModel(edits, WheelMessage.None, others);
        }

        var tracks = unsupported.Where(s => !files[s.Index].IsDirectory && files[s.Index].Audio is { HasVideo: false })
            .Select(s => s.Index).ToList();
        if (tracks.Count > 0)
        {
            if (eligible.Count > 0)
            {
                return new ToolWheelModel([], WheelMessage.NoCommonTarget, []);
            }

            var others = unsupported.Where(s => files[s.Index].IsDirectory || files[s.Index].Audio is not { HasVideo: false }).ToList();
            var edits = AudioTools.All
                .Where(d => d.Tool != AudioTool.Merge || tracks.Count is >= 2 and <= VideoTools.MaxMergeClips)
                .Select(d => new ToolWheelItem(null, tracks, others, [], d.Presets[0].ToString(), false, Audio: d))
                .ToList();
            return new ToolWheelModel(edits, WheelMessage.None, others);
        }

        if (eligible.Count == 0)
        {
            var message = unsupported.All(s => s.Reason == SkipReason.Folder)
                ? WheelMessage.FoldersNotSupported
                : WheelMessage.NoSupportedFiles;
            return new ToolWheelModel([], message, unsupported);
        }

        var items = new List<ToolWheelItem>();
        foreach (var tool in catalog.Tools)
        {
            if (eligible.Count < tool.MinFiles || eligible.Count > tool.MaxFiles || !eligible.All(e => tool.Inputs.Contains(e.Format)))
            {
                continue;
            }

            var custom = tool.HasCustom && (!tool.CustomSingleFileOnly || eligible.Count == 1);
            items.Add(new ToolWheelItem(tool.Id, [.. eligible.Select(e => e.Index)], unsupported, tool.Presets, tool.DefaultPresetId, custom));
        }

        return new ToolWheelModel(items, items.Count == 0 ? WheelMessage.NoSupportedFiles : WheelMessage.None, unsupported);
    }
}
