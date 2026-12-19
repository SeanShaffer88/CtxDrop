namespace CtxDrop.Core;

public enum ActionMode { PerFile, Batch }

/// <summary>
/// The name of one output, as the (stem, extension) pair a handler asks
/// <see cref="JobContext"/> for. The factories are the stem rules of the job layer
/// itself — JobContext forms its stems through them, and an action states its
/// planned name through them too, so the two can never drift apart.
/// </summary>
public readonly record struct PlannedName(string Stem, string Ext, bool Folder = false)
{
    /// <summary>The stem rule of JobContext.NewOutput: the suffix joins the stem only
    /// when the extension stays the same, so a conversion renames the extension instead.</summary>
    public static PlannedName FromOutput(InputItem item, string ext, string suffixIfSameExt) =>
        new(item.Stem + (string.Equals(ext, item.Ext, StringComparison.OrdinalIgnoreCase) ? suffixIfSameExt : ""), ext);

    /// <summary>The stem rule of JobContext.NewSuffixed: the suffix always joins the stem.</summary>
    public static PlannedName FromSuffix(InputItem item, string suffix, string ext) =>
        new(item.Stem + suffix, ext);

    /// <summary>The stem rule of JobContext.NewFolder: a folder named stem + suffix.</summary>
    public static PlannedName FolderOf(InputItem item, string suffix) =>
        new(item.Stem + suffix, "", Folder: true);
}

public sealed class DropAction
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Section { get; init; }
    /// <summary>English detail line; a format string when <see cref="DetailArgs"/> is set (so translations keep the values).</summary>
    public string? Detail { get; init; }
    /// <summary>Optional presentation-only category keys; action IDs and execution contracts remain unchanged.</summary>
    public IReadOnlyList<string>? MenuPath { get; init; }
    /// <summary>Presentation-only compatibility alias; execution remains bound to this stable ID.</summary>
    public string? MenuAliasOf { get; init; }
    public object[]? DetailArgs { get; init; }
    public string? DetailText => Detail is null || DetailArgs is null ? Detail : string.Format(CultureInfo.InvariantCulture, Detail, DetailArgs);
    public Func<InputItem, bool> Accepts { get; init; } = _ => true;
    public Func<InputItem, bool> NeedsFfmpeg { get; init; } = _ => false;
    /// <summary>Document conversions run through LibreOffice.</summary>
    public bool NeedsOffice { get; init; }
    public IReadOnlyList<ParamDef> Params { get; init; } = [];
    public ActionMode Mode { get; init; } = ActionMode.PerFile;

    /// <summary>
    /// Rule for the accepted files as a whole (e.g. "exactly two"): returns null when they qualify, otherwise
    /// an English reason. The menu hides the action; the command line refuses with the reason.
    /// </summary>
    public Func<IReadOnlyList<InputItem>, string?>? Selection { get; init; }
    /// <summary>Short English description of <see cref="Selection"/> for action listings, e.g. "exactly 2 files".</summary>
    public string? SelectionNote { get; init; }

    /// <summary>The files this action would run on, or none when the selection rule fails.</summary>
    public List<InputItem> Targets(IEnumerable<InputItem> items)
    {
        var accepted = items.Where(Accepts).ToList();
        return accepted.Count > 0 && Selection?.Invoke(accepted) is not null ? [] : accepted;
    }

    /// <summary>Background work that produces files (or clipboard text).</summary>
    public Func<JobContext, CancellationToken, Task>? Run { get; init; }

    /// <summary>
    /// The name this action gives one input's output, when that name is fixed by the
    /// input and the parameters alone — the <see cref="PlannedName"/> the handler asks
    /// JobContext for. Null when the name depends on the file's content, on a tool's
    /// probe, or on the other files of a batch: a surface that plans ahead (the watch
    /// preview) then shows the output folder rather than a guessed name. The values
    /// handed over are the run's resolved parameters (Automation.ResolveParams on the
    /// caller's values), so a delegate reads them the way the handler's JobContext
    /// would. A delegate also returns null for an input the handler would skip on
    /// parameter grounds alone (no tags to set, no watermark text, a resize that
    /// changes nothing), because that run produces no output to name.
    /// </summary>
    public Func<InputItem, IReadOnlyDictionary<string, string>, PlannedName?>? PlannedOutput { get; init; }

    /// <summary>Immediate UI-thread work (copy path, reveal). The menu closes afterwards.</summary>
    public Action<IReadOnlyList<InputItem>>? Instant { get; init; }

    /// <summary>Catalog descriptor for descriptor-driven (external-CLI) actions; null for hand-written ones (the catalog generates it).</summary>
    public ActionDescriptor? Descriptor { get; init; }

    /// <summary>The saved chain this action runs, when it is one (see <see cref="ActionChains"/>); null for plain actions.</summary>
    public ChainDef? Chain { get; init; }

    /// <summary>External tool this action needs beyond FFmpeg/LibreOffice (mirrors the descriptor's requirement).</summary>
    public Capability RequiredCapability { get; init; } = Capability.None;

    /// <summary>
    /// True when the action's work can change its input files themselves — an outside program
    /// (custom actions) rather than the pipeline's own handlers, which only ever write to
    /// reserved outputs. The runner copies each input into the run's backup batch before the
    /// work starts, so undo can put the original back exactly as it was.
    /// </summary>
    public bool MayTouchInputs { get; init; }

    /// <summary>
    /// True when a multi-file run of this action can run one file first and show the
    /// result before the rest follow (the picker's sample step, see <see cref="SampleFlow"/>).
    /// Set only on actions whose result is hard to judge from the settings alone.
    /// </summary>
    public bool SampleCapable { get; init; }

    public Func<int, string>? TitleForCount { get; init; }
    public string TitleFor(int n) => TitleForCount?.Invoke(n) ?? Title;
}

public static class Sections
{
    public const string Video = "Video", Image = "Image", Audio = "Audio", Archive = "Archive",
        Text = "Text", Document = "Document", Custom = "Custom", File = "File";

    public static FileKind? KindOf(string section) => section switch
    {
        Video => FileKind.Video, Image => FileKind.Image, Audio => FileKind.Audio,
        Archive => FileKind.Archive, Text => FileKind.Text, Document => FileKind.Document, _ => null,
    };

    /// <summary>Kind sections ordered by how many dropped items they cover, then Custom, then File.</summary>
    public static List<string> Ordered(IReadOnlyList<InputItem> items)
    {
        string[] kinds = [Video, Image, Audio, Document, Archive, Text];
        var ordered = kinds
            .Select((s, i) => (s, i, n: items.Count(x => x.Kind == KindOf(s))))
            .OrderByDescending(t => t.n).ThenBy(t => t.i)
            .Select(t => t.s).ToList();
        ordered.Add(Custom);
        ordered.Add(File);
        return ordered;
    }
}

public static partial class ActionRegistry
{
    static bool Usable(InputItem i) => i.Readable && i.Size > 0;
    static bool IsVideo(InputItem i) => Usable(i) && i.Kind == FileKind.Video;
    static bool IsAudio(InputItem i) => Usable(i) && i.Kind == FileKind.Audio;
    // Formats whose tags FFmpeg writes back reliably. WAV is out: its tag
    // chunk holds only some fields, and many players never read it.
    static bool IsTaggableAudio(InputItem i) => IsAudio(i)
        && i.Ext is ".mp3" or ".m4a" or ".m4b" or ".flac" or ".ogg" or ".opus";
    static bool IsStill(InputItem i) => Usable(i) && i.Kind == FileKind.Image && !i.Animated;
    static bool IsAnimatedGif(InputItem i) => Usable(i) && i.Kind == FileKind.Image && i.Animated;
    static readonly Func<InputItem, bool> Always = _ => true;
    static readonly Func<InputItem, bool> NotGdi = i => !i.GdiDecodable;
    static bool IsDoc(InputItem i, string family) => Usable(i) && i.Kind == FileKind.Document && i.Format == family;
    static bool IsEbook(InputItem i) => Usable(i) && i.Ext is ".epub" or ".mobi" or ".azw3" or ".fb2";
    /// <summary>The Office files Print takes, by extension (PDF goes through IsDoc).</summary>
    static readonly HashSet<string> PrintableExts = new(StringComparer.OrdinalIgnoreCase)
        { ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".odt", ".ods", ".odp", ".rtf" };
    static bool IsPrintableDoc(InputItem i) => Usable(i) && i.Kind == FileKind.Document && PrintableExts.Contains(i.Ext);
    static bool IsText(InputItem i, params string[] exts) => Usable(i) && i.Kind == FileKind.Text && exts.Contains(i.Ext);
    static bool IsHtml(InputItem i) => IsText(i, ".html", ".htm");
    static bool IsCsv(InputItem i) => IsText(i, ".csv", ".tsv");
    static bool IsJson(InputItem i) => IsText(i, ".json", ".jsonc");
    static bool IsSubtitle(InputItem i) => IsText(i, ".srt", ".vtt", ".ass");

    static IReadOnlyList<ParamDef> CompareParams =>
    [
        new("format", "Result", ParamKind.Choice, "html", Choices: ["html", "diff"],
            ChoiceLabels: ["Side by side (.html)", "Unified diff (.diff)"]),
        new("ignorespace", "Ignore changes in spaces", ParamKind.Bool, "false"),
    ];

    static ParamDef Start => new("start", "Start time", ParamKind.Time, "0", Hint: "e.g. 0:05 or 12.5");

    public static List<DropAction> Create(Settings s)
    {
        var a = new List<DropAction>();

        // ── Video ────────────────────────────────────────────────────────────────
        a.Add(Video("video.gif", "Make GIF", "15 fps · 480 px wide", (c, ct) => Handlers.Gif(c, ct, 15, 480, null, null), sample: true,
            planned: (i, _) => PlannedName.FromOutput(i, ".gif", "_anim")));
        a.Add(Video("video.gif.small", "Make small GIF", "10 fps · 320 px wide", (c, ct) => Handlers.Gif(c, ct, 10, 320, null, null), sample: true,
            planned: (i, _) => PlannedName.FromOutput(i, ".gif", "_anim")));
        a.Add(Video("video.gif.custom", "Make GIF…", "Choose fps, width and clip",
            (c, ct) => Handlers.Gif(c, ct, c.Int("fps", 15), c.Int("width", 480), c.Time("start"), c.Time("length")),
            [
                new("fps", "Frames per second", ParamKind.Int, "15", 1, 60),
                new("width", "Width in px (0 = original)", ParamKind.Int, "480", 0, 7680),
                Start,
                new("length", "Length in seconds", ParamKind.Time, "", Optional: true, Hint: "blank = to the end"),
            ], sample: true,
            planned: (i, _) => PlannedName.FromOutput(i, ".gif", "_anim")));
        a.Add(Video("video.mp4", "Convert to MP4", "H.264 · plays everywhere", (c, ct) => Handlers.H264(c, ct, 23, 0, null),
            planned: (i, _) => PlannedName.FromOutput(i, ".mp4", "_h264")));
        a.Add(Video("video.compress", "Compress for sharing", "≤ 1280 px · smaller file", (c, ct) => Handlers.H264(c, ct, 28, 1280, "_small"),
            planned: (i, _) => PlannedName.FromSuffix(i, "_small", ".mp4")));
        a.Add(Video("video.webm", "Convert to WebM", "VP9 + Opus", Handlers.WebM,
            planned: (i, _) => PlannedName.FromOutput(i, ".webm", "_vp9")));
        a.Add(Video("video.mkv", "Remux to MKV", "No re-encode · fast", Handlers.Remux, accepts: i => IsVideo(i) && i.Format != "mkv",
            planned: (i, _) => PlannedName.FromOutput(i, ".mkv", "_remux")));
        a.Add(Video("video.mp3", "Extract audio (MP3)", null, (c, ct) => Handlers.ExtractAudio(c, ct, ".mp3"),
            planned: (i, _) => PlannedName.FromOutput(i, ".mp3", "_audio")));
        a.Add(Video("video.wav", "Extract audio (WAV)", null, (c, ct) => Handlers.ExtractAudio(c, ct, ".wav"),
            planned: (i, _) => PlannedName.FromOutput(i, ".wav", "_audio")));
        a.Add(ExternalActions.Create(ExternalActions.ExtraRows[1], FileKind.Video));
        foreach (var row in ExternalActions.MoreRows.Where(r => r.Category == Sections.Video))
            a.Add(ExternalActions.Create(row, FileKind.Video));
        a.Add(Video("video.mute", "Remove audio", "No re-encode", Handlers.Mute,
            planned: (i, _) => PlannedName.FromSuffix(i, "_muted", i.Ext)));
        a.Add(Video("video.trim", "Trim…", "Cut a clip by time", Handlers.TrimVideo,
            [
                Start,
                new("end", "End time", ParamKind.Time, "", Optional: true, Hint: "blank = to the end"),
                new("precise", "Frame-accurate (re-encodes to MP4)", ParamKind.Bool, "true"),
            ], sample: true,
            planned: (i, p) => PBool(p, "precise")
                ? PlannedName.FromSuffix(i, "_trim", ".mp4")
                : PlannedName.FromSuffix(i, "_trim", i.Ext)));
        a.Add(Video("video.still", "Save a frame as PNG…", null, Handlers.Still,
            [new("at", "Time", ParamKind.Time, "0", Hint: "e.g. 1:23")],
            planned: (i, _) => PlannedName.FromSuffix(i, "_frame", ".png")));
        a.Add(Video("video.scale", "Resize…", "4K, 1080p, 720p or 480p · MP4", MediaHandlers.ScaleVideo,
            [new("height", "Size", ParamKind.Choice, "720", Choices: ["2160", "1440", "1080", "720", "480", "360"],
                ChoiceLabels: ["2160p (4K)", "1440p", "1080p (Full HD)", "720p (HD)", "480p", "360p"])],
            planned: (i, p) => PlannedName.FromSuffix(i, $"_{PInt(p, "height", 720)}p", ".mp4")));
        a.Add(Video("video.rotate", "Rotate…", "Re-encodes to MP4", MediaHandlers.RotateVideo,
            [new("rotate", "Direction", ParamKind.Choice, "cw", Choices: ["cw", "ccw", "180"],
                ChoiceLabels: ["90° clockwise", "90° counter-clockwise", "180°"])],
            planned: (i, _) => PlannedName.FromSuffix(i, "_rotated", ".mp4")));
        a.Add(Video("video.normalize", "Normalize loudness", "EBU R128 · −16 LUFS · to MP4", Handlers.NormalizeMediaVideo, LoudnessParams(),
            planned: (i, _) => PlannedName.FromSuffix(i, "_normalized", ".mp4")));
        a.Add(Video("video.fit", "Shrink to a set size…", "Writes an MP4 copy under the size limit", Handlers.FitVideo,
            [new("maxmb", "Max size (MiB)", ParamKind.Number, "25", 1, 10240, Hint: "1 MiB = 1,048,576 bytes. For a 30 MB limit (30,000,000 bytes), enter 28.61 MiB.")],
            planned: (i, _) => PlannedName.FromSuffix(i, "_fitted", ".mp4")));
        a.Add(new DropAction
        {
            Id = "video.join", Title = "Join video files", Detail = "One MP4, in drop order · CtxDrop fits all sizes to the first file", Section = Sections.Video,
            Mode = ActionMode.Batch, NeedsFfmpeg = Always, Run = Handlers.JoinVideos,
            Accepts = IsVideo,
            Selection = items => items.Count >= 2 ? null : $"needs at least 2 video files ({items.Count} given)",
            SelectionNote = "2 or more files",
        });
        a.Add(Video("video.speed", "Change speed…", "Re-encodes to MP4", MediaHandlers.SpeedVideo,
            [new("tempo", "Speed", ParamKind.Choice, "1.5",
                Choices: ["0.5", "0.75", "1.25", "1.5", "2.0"],
                ChoiceLabels: ["0.5× (half speed)", "0.75×", "1.25×", "1.5×", "2× (double speed)"])],
            planned: (i, _) => PlannedName.FromSuffix(i, "_speed", ".mp4")));
        a.Add(Video("video.frames", "Extract frames…", "PNG or JPG sequence into a folder", Handlers.Frames,
            [
                new("fps", "Frames per second", ParamKind.Number, "1", 0.01, 120),
                new("framesmode", "Frame mode", ParamKind.Choice, "rate",
                    Choices: ["rate", "every"],
                    ChoiceLabels: ["At a set rate", "Every frame"]),
                new("framesformat", "Frame format", ParamKind.Choice, "png",
                    Choices: ["png", "jpg"],
                    ChoiceLabels: ["PNG", "JPG"]),
            ],
            planned: (i, _) => PlannedName.FolderOf(i, "_frames")));
        a.Add(Video("sub.convert", "Convert subtitles…", "To SRT, WebVTT or ASS · via FFmpeg", Handlers.ConvertSubtitles,
            [new("subformat", "Target format", ParamKind.Choice, "srt",
                Choices: ["srt", "vtt", "ass"],
                ChoiceLabels: ["SubRip (.srt)", "WebVTT (.vtt)", "ASS (.ass)"])],
            accepts: IsSubtitle,
            planned: (i, p) =>
            {
                var target = "." + PStr(p, "subformat");
                return string.Equals(target, i.Ext, StringComparison.OrdinalIgnoreCase)
                    ? null
                    : PlannedName.FromOutput(i, target, "_converted");
            }));
        a.Add(new DropAction
        {
            Id = "sub.shift", Title = "Change subtitle times…", Detail = "Move every cue earlier or later · SRT and WebVTT",
            Section = Sections.Video, Run = Handlers.ShiftSubtitles, Accepts = IsSubtitle,
            Params = [new("offset", "Offset in seconds", ParamKind.Number, "1", -3600, 3600,
                Hint: "a negative value moves cues earlier")],
            // ASS always fails in the handler, and a zero offset always skips: no output either way.
            PlannedOutput = (i, p) => i.Ext == ".ass" || Math.Abs(PNum(p, "offset", 1)) < 0.0005
                ? null
                : PlannedName.FromSuffix(i, "_shifted", i.Ext),
        });
        a.Add(new DropAction
        {
            Id = "sub.retime", Title = "Correct subtitle timing drift…", Section = Sections.Video,
            Detail = "Scale SRT or WebVTT cue times, then apply an offset. Does not edit the source.",
            Run = Handlers.RetimeSubtitles,
            Accepts = i => IsText(i, ".srt", ".vtt") && i.Size is > 0 and <= Handlers.PlainTextConversionMaxBytes,
            Params = [new("timing_scale", "Timing scale (%)", ParamKind.Number, "100", 25, 400,
                Hint: "use more than 100 for cues that become early"),
                new("timing_offset", "Offset in seconds", ParamKind.Number, "0", -3600, 3600,
                    Hint: "applied after scaling")],
            PlannedOutput = (i, p) => SubtitleRetime.TryReadParams(PStr(p, "timing_scale"), PStr(p, "timing_offset"),
                out var scale, out var offset) && (scale != 100 || offset != 0)
                ? PlannedName.FromSuffix(i, "_retimed", i.Ext) : null,
        });
        a.Add(Video("video.subs.extract", "Extract subtitles", "One file per subtitle track · into a folder", Handlers.ExtractSubtitles,
            planned: (i, _) => PlannedName.FolderOf(i, "_subs")));
        a.Add(new DropAction
        {
            Id = "video.subs.embed", Title = "Add subtitle track…", Detail = "Writes an MP4 with a selectable subtitle track",
            Section = Sections.Video, Mode = ActionMode.Batch, NeedsFfmpeg = Always, Run = Handlers.EmbedSubtitles,
            Accepts = i => IsVideo(i) || IsSubtitle(i),
            Selection = items => items.Count == 2
                    && items.Count(i => i.Kind == FileKind.Video) == 1
                    && items.Count(IsSubtitle) == 1
                ? null : "needs exactly one video file and one subtitle file",
            SelectionNote = "one video + one subtitle file",
        });

        // ── Image ────────────────────────────────────────────────────────────────
        AddMediaUtilities(a);
        AddImageUtilities(a);
        a.Add(Image("image.png", "Convert to PNG", "One still image; 8 bits per channel", (c, ct) => Handlers.ConvertImage(c, ct, "png"), i => i.Format != "png",
            planned: (i, _) => PlannedName.FromOutput(i, ImageOps.ExtFor("png"), "_converted")));
        a.Add(Image("image.jpg", "Convert to JPG", "Quality {0}", (c, ct) => Handlers.ConvertImage(c, ct, "jpeg"), i => i.Format != "jpeg", detailArgs: [s.JpegQuality],
            planned: (i, _) => PlannedName.FromOutput(i, ImageOps.ExtFor("jpeg"), "_converted")));
        a.Add(Image("image.webp", "Convert to WebP", "One lossy still image", (c, ct) => Handlers.ConvertImage(c, ct, "webp"), i => i.Format != "webp",
            [new("quality", "Quality", ParamKind.Int, ImageOps.DefaultWebpQuality(s).ToString(CultureInfo.InvariantCulture), 0, 100)], ffmpeg: Always,
            planned: (i, _) => PlannedName.FromOutput(i, ImageOps.ExtFor("webp"), "_converted")));
        foreach (var row in ExternalActions.DepthRows.Where(r => r.Category == Sections.Image))
            a.Add(ExternalActions.Create(row, FileKind.Image));
        a.Add(Image("image.half", "Resize to 50%", null, (c, ct) => Handlers.Resize(c, ct, (w, h) => ImageOps.ScalePercent(w, h, 50)),
            planned: ResizePlan((w, h) => ImageOps.ScalePercent(w, h, 50))));
        a.Add(Image("image.fit1920", "Fit within 1920 px", "Does not make images larger", (c, ct) => Handlers.Resize(c, ct, (w, h) => ImageOps.FitWithin(w, h, 1920, 1920)),
            planned: ResizePlan((w, h) => ImageOps.FitWithin(w, h, 1920, 1920))));
        a.Add(Image("image.fit1280", "Fit within 1280 px", "Does not make images larger", (c, ct) => Handlers.Resize(c, ct, (w, h) => ImageOps.FitWithin(w, h, 1280, 1280)),
            planned: ResizePlan((w, h) => ImageOps.FitWithin(w, h, 1280, 1280))));
        a.Add(Image("image.resize", "Resize…", "By percent or max size", Handlers.ResizeCustom, null,
            [
                new("percent", "Scale %", ParamKind.Number, "100", 1, 1000, Hint: "CtxDrop uses this when the maximum sizes are 0"),
                new("maxw", "Max width (0 = any)", ParamKind.Int, "0", 0, 65535),
                new("maxh", "Max height (0 = any)", ParamKind.Int, "0", 0, 65535),
            ], sample: true,
            planned: (i, p) => ResizePlan((w, h) => PInt(p, "maxw", 0) > 0 || PInt(p, "maxh", 0) > 0
                ? ImageOps.FitWithin(w, h, PInt(p, "maxw", 0), PInt(p, "maxh", 0))
                : ImageOps.ScalePercent(w, h, PNum(p, "percent", 100)))(i, p)));
        a.Add(Image("image.compress", "Compress (JPG)", "Quality 75 · max 2560 px", Handlers.CompressImage,
            planned: (i, _) => PlannedName.FromSuffix(i, "_small", ".jpg")));
        a.Add(Image("image.fit", "Shrink to a set size…", "Writes a copy under the size limit", Handlers.FitImage, null,
            [
                new("maxkb", "Max size (KiB)", ParamKind.Int, "500", 5, 102400, Hint: "1 KiB = 1,024 bytes. For a 500 KB limit (500,000 bytes), enter 488 KiB."),
                new("fitformat", "Output format", ParamKind.Choice, "keep",
                    Choices: ["keep", "jpeg", "webp"],
                    ChoiceLabels: ["Keep format", "JPEG", "WebP"]),
            ], sample: true,
            planned: (i, p) =>
            {
                var fmt = PStr(p, "fitformat") switch
                {
                    "jpeg" => "jpeg",
                    "webp" => "webp",
                    _ => i.Format is "jpeg" or "png" ? i.Format : "jpeg",
                };
                return PlannedName.FromSuffix(i, "_fitted", fmt == i.Format ? i.Ext : ImageOps.ExtFor(fmt));
            }));
        a.Add(Image("image.strip", "Strip metadata", "Removes EXIF/GPS · lossless for JPG/PNG", Handlers.StripMetadata, ImageOps.CanStripMetadata, ffmpeg: _ => ImageOps.RequiresExternalCodec,
            planned: (i, _) => i.Format == "png" || (i.Format == "jpeg" && ImageOps.ReadOrientation(i.Path) <= 1)
                ? PlannedName.FromSuffix(i, "_clean", i.Ext)
                : PlannedName.FromSuffix(i, "_clean", ImageOps.KeepExt(i))));
        a.Add(Image("image.rotcw", "Rotate 90° clockwise", null, (c, ct) => Handlers.Rotate(c, ct, RotateFlipType.Rotate90FlipNone, "_rotated"),
            planned: (i, _) => PlannedName.FromSuffix(i, "_rotated", ImageOps.KeepExt(i))));
        a.Add(Image("image.rotccw", "Rotate 90° counter-clockwise", null, (c, ct) => Handlers.Rotate(c, ct, RotateFlipType.Rotate270FlipNone, "_rotated"),
            planned: (i, _) => PlannedName.FromSuffix(i, "_rotated", ImageOps.KeepExt(i))));
        a.Add(Image("image.rot180", "Rotate 180°", null, (c, ct) => Handlers.Rotate(c, ct, RotateFlipType.Rotate180FlipNone, "_rotated180"),
            planned: (i, _) => PlannedName.FromSuffix(i, "_rotated180", ImageOps.KeepExt(i))));
        a.Add(Image("image.flip", "Flip horizontally", null, (c, ct) => Handlers.Rotate(c, ct, RotateFlipType.RotateNoneFlipX, "_flipped"),
            planned: (i, _) => PlannedName.FromSuffix(i, "_flipped", ImageOps.KeepExt(i))));
        a.Add(Image("image.flipv", "Flip vertically", null, (c, ct) => Handlers.Rotate(c, ct, RotateFlipType.RotateNoneFlipY, "_flipped_vertical"),
            planned: (i, _) => PlannedName.FromSuffix(i, "_flipped_vertical", ImageOps.KeepExt(i))));
        a.Add(Image("image.watermark", "Add watermark…", "Text at the bottom-right corner", Handlers.Watermark, null,
            [new("text", "Watermark text", ParamKind.Text, "", Optional: true, Hint: "e.g. © 2026 Alex")],
            planned: (i, p) => PStr(p, "text").Trim().Length == 0
                ? null
                : PlannedName.FromSuffix(i, "_watermarked", ImageOps.KeepExt(i))));
        a.Add(Image("image.gray", "Black and white", null, MediaHandlers.Grayscale,
            planned: (i, _) => PlannedName.FromSuffix(i, "_bw", ImageOps.KeepExt(i))));
        a.Add(Image("image.invert", "Invert colors", null, MediaHandlers.Invert,
            planned: (i, _) => PlannedName.FromSuffix(i, "_inverted", ImageOps.KeepExt(i))));
        a.Add(Image("image.trim", "Trim borders", "Removes plain edges", MediaHandlers.TrimBorders,
            planned: (i, _) => PlannedName.FromSuffix(i, "_trimmed", ImageOps.KeepExt(i))));
        a.Add(Image("image.square", "Pad to square", "Transparent or white edges", MediaHandlers.Square,
            planned: (i, _) => PlannedName.FromSuffix(i, "_square", ImageOps.KeepExt(i))));
        a.Add(Image("image.thumb", "Thumbnail (256 px)", null, Handlers.Thumbnail,
            planned: (i, _) => PlannedName.FromSuffix(i, "_thumb",
                i.Format is "png" or "gif" or "ico" or "webp" or "tiff" ? ".png" : ".jpg")));
        a.Add(Image("image.ico", "Make .ico icon", "16–256 px sizes", (c, ct) => Handlers.ConvertImage(c, ct, "ico"), i => i.Format != "ico",
            planned: (i, _) => PlannedName.FromOutput(i, ImageOps.ExtFor("ico"), "_converted")));
        a.Add(new DropAction
        {
            Id = "image.pdf", Title = "Convert to PDF", Detail = "One page per image", Section = Sections.Image,
            Mode = ActionMode.Batch, Accepts = IsStill, NeedsFfmpeg = NotGdi, Run = Handlers.ImagesToPdf,
            TitleForCount = n => n == 1 ? "Convert to PDF" : $"Combine {n} images into one PDF",
            // A one-file run takes the handler's single-image branch (BatchStem is the file's stem).
            PlannedOutput = (i, _) => PlannedName.FromOutput(i, ".pdf", "_images"),
        });
        a.Add(new DropAction
        {
            Id = "comic.build", Title = "Make comic (.cbz)", Detail = "One page per image, in drop order", Section = Sections.Image,
            Mode = ActionMode.Batch, Accepts = IsStill, Run = Handlers.BuildComic,
            TitleForCount = n => n == 1 ? "Make comic (.cbz)" : $"Combine {n} images into one comic (.cbz)",
            PlannedOutput = (i, _) => new PlannedName(i.Stem, ".cbz"),
        });
        a.Add(new DropAction
        {
            Id = "image.combine", Title = "Combine images…", Detail = "Side by side, stacked or a contact sheet", Section = Sections.Image,
            Mode = ActionMode.Batch, Accepts = IsStill, NeedsFfmpeg = NotGdi, Run = MediaHandlers.Combine,
            Params = [new("layout", "Layout", ParamKind.Choice, "grid", Choices: ["grid", "row", "column"],
                ChoiceLabels: ["Contact sheet (grid)", "Side by side", "Stacked"])],
            TitleForCount = n => n == 1 ? "Combine images…" : $"Combine {n} images…",
            PlannedOutput = (i, p) => new PlannedName(
                i.Stem + ((PStr(p, "layout") is { Length: > 0 } s ? s : "grid") == "grid" ? " contact sheet" : " combined"), ".png"),
        });
        a.Add(new DropAction
        {
            Id = "image.compare", Title = "Compare images…", Detail = "Shows the pixels that are different", Section = Sections.Image,
            Mode = ActionMode.Batch, Accepts = IsStill, NeedsFfmpeg = NotGdi, Run = CompareHandlers.Images,
            Selection = CompareHandlers.ExactlyTwo, SelectionNote = "exactly 2 files",
            Params = [new("tolerance", "Ignore differences up to (0–255)", ParamKind.Int, "16", 0, 255, Hint: "0 = any change counts")],
        });
        a.Add(new DropAction
        {
            Id = "image.gif2mp4", Title = "Animated GIF to MP4", Detail = "Much smaller, same look", Section = Sections.Image,
            Accepts = IsAnimatedGif, NeedsFfmpeg = Always, Run = Handlers.GifToMp4,
            PlannedOutput = (i, _) => PlannedName.FromOutput(i, ".mp4", "_video"),
        });

        // ── Audio ────────────────────────────────────────────────────────────────
        foreach (var (ext, label) in new[] { (".mp3", "MP3"), (".m4a", "M4A (AAC)"), (".wav", "WAV"), (".flac", "FLAC"), (".ogg", "OGG Vorbis") })
        {
            var e = ext;
            a.Add(Audio($"audio{e}", $"Convert to {label}", null, (c, ct) => Handlers.ConvertAudio(c, ct, e),
                accepts: i => IsAudio(i) && !string.Equals(i.Ext, e, StringComparison.OrdinalIgnoreCase),
                planned: (i, _) => PlannedName.FromOutput(i, e, "_converted")));
        }
        a.Add(ExternalActions.Create(ExternalActions.ExtraRows[0], FileKind.Audio));
        foreach (var row in ExternalActions.MoreRows.Concat(ExternalActions.DepthRows).Where(r => r.Category == Sections.Audio))
            a.Add(ExternalActions.Create(row, FileKind.Audio));
        a.Add(Audio("audio.normalize", "Normalize loudness", "EBU R128 · −16 LUFS", Handlers.NormalizeMediaAudio, ps: LoudnessParams(),
            planned: (i, _) => PlannedName.FromSuffix(i, "_normalized", Handlers.SameAudioExt(i))));
        a.Add(new DropAction
        {
            Id = "audio.join", Title = "Join audio files", Detail = "One MP3, in drop order", Section = Sections.Audio,
            Mode = ActionMode.Batch, NeedsFfmpeg = Always, Run = Handlers.JoinAudio,
            Accepts = IsAudio,
            Selection = items => items.Count >= 2 ? null : $"needs at least 2 audio files ({items.Count} given)",
            SelectionNote = "2 or more files",
        });
        a.Add(Audio("audiobook.chapters", "Split into chapters", "One file per chapter · into a folder", Handlers.SplitChapters,
            planned: (i, _) => PlannedName.FolderOf(i, "_chapters")));
        a.Add(new DropAction
        {
            Id = "audiobook.merge", Title = "Merge into audiobook", Detail = "One M4B with a chapter per file, in drop order", Section = Sections.Audio,
            Mode = ActionMode.Batch, NeedsFfmpeg = Always, Run = Handlers.MergeAudiobook,
            Accepts = IsAudio,
            Selection = items => items.Count >= 2 ? null : $"needs at least 2 audio files ({items.Count} given)",
            SelectionNote = "2 or more files",
        });
        a.Add(Audio("audio.mono", "Convert to mono", null, MediaHandlers.Mono,
            planned: (i, _) => PlannedName.FromSuffix(i, "_mono", Handlers.SameAudioExt(i))));
        a.Add(Audio("audio.waveform", "Waveform image", "PNG", MediaHandlers.Waveform,
            planned: (i, _) => PlannedName.FromSuffix(i, "_waveform", ".png")));
        a.Add(Audio("audio.trim", "Trim…", "Cut a segment by time", Handlers.TrimAudio,
            ps: [Start, new("end", "End time", ParamKind.Time, "", Optional: true, Hint: "blank = to the end")],
            planned: (i, _) => PlannedName.FromSuffix(i, "_trim", Handlers.SameAudioExt(i))));
        a.Add(Audio("audio.tags", "Edit tags…", "Title, artist, album and more · no re-encode", Handlers.SetTags,
            accepts: IsTaggableAudio,
            ps: [new("title", "Title", ParamKind.Text, "", Optional: true),
                 new("artist", "Artist", ParamKind.Text, "", Optional: true),
                 new("album", "Album", ParamKind.Text, "", Optional: true),
                 new("year", "Year", ParamKind.Text, "", Optional: true, Hint: "4 digits, e.g. 2026"),
                 new("track", "Track", ParamKind.Text, "", Optional: true, Hint: "e.g. 3 or 3/12"),
                 new("genre", "Genre", ParamKind.Text, "", Optional: true),
                 new("clear", "Remove the current tags first", ParamKind.Bool, "false")],
            // No tag value and no clear: the handler skips, so there is no output to name.
            planned: (i, p) => PBool(p, "clear")
                || new[] { "title", "artist", "album", "year", "track", "genre" }.Any(k => PStr(p, k).Trim().Length > 0)
                ? PlannedName.FromSuffix(i, "_tagged", i.Ext)
                : null));
        a.Add(Audio("audio.fade", "Fade in / out…", "Fades the start and the end", Handlers.FadeAudio,
            ps: [new("fadein", "Fade in (seconds)", ParamKind.Number, "2", 0, 60),
                 new("fadeout", "Fade out (seconds)", ParamKind.Number, "2", 0, 60)],
            // Both fades at zero: the handler skips, so there is no output to name.
            planned: (i, p) => PNum(p, "fadein", 2) <= 0 && PNum(p, "fadeout", 2) <= 0
                ? null
                : PlannedName.FromSuffix(i, "_faded", Handlers.SameAudioExt(i))));
        a.Add(Audio("audio.silence", "Remove silence…", "Removes the quiet parts", Handlers.RemoveSilence,
            ps: [new("silencemode", "Silence to remove", ParamKind.Choice, "ends",
                    Choices: ["ends", "all"],
                    ChoiceLabels: ["Start and end only", "Throughout the file"]),
                 new("threshold", "Silence threshold (dB)", ParamKind.Number, "-50", -80, -20)],
            planned: (i, _) => PlannedName.FromSuffix(i, "_nosilence", Handlers.SameAudioExt(i))));
        a.Add(Audio("audio.denoise", "Reduce noise…", "Removes background hiss", Handlers.DenoiseAudio,
            ps: [new("strength", "Strength", ParamKind.Number, "12", 0, 97,
                    Hint: "a higher value removes more noise · too high a value can make the sound dull")],
            planned: (i, _) => PlannedName.FromSuffix(i, "_denoised", Handlers.SameAudioExt(i))));
        a.Add(Audio("audio.split", "Split into parts…", "By length, or at silence", Handlers.SplitAudio,
            ps:
            [
                new("splitmode", "Split mode", ParamKind.Choice, "length",
                    Choices: ["length", "silence"],
                    ChoiceLabels: ["By length", "At silence"]),
                new("splitminutes", "Minutes per part", ParamKind.Number, "10", 1, 240),
                new("splitdb", "Silence threshold (dB)", ParamKind.Number, "-50", -80, -20),
            ],
            planned: (i, _) => PlannedName.FolderOf(i, "_parts")));
        a.Add(Audio("audio.cue.split", "Split by cue sheet", "Tracks from the .cue file beside the audio", Handlers.SplitByCue,
            // No cue sheet beside the file: the handler skips, so there is no output to name.
            planned: (i, _) => File.Exists(Path.Combine(i.Dir, i.Stem + ".cue"))
                ? PlannedName.FolderOf(i, "_tracks")
                : null));

        // ── Documents (LibreOffice) ──────────────────────────────────────────────
        bool AnyOffice(InputItem i) => IsDoc(i, "word") || IsDoc(i, "sheet") || IsDoc(i, "slides");
        a.Add(Doc("doc.pdf", "Convert to PDF", null, OfficeTarget.Pdf, i => AnyOffice(i) || IsHtml(i)));
        a.Add(Doc("doc.docx", "Convert to Word (.docx)", null, OfficeTarget.Docx, i => (IsDoc(i, "word") && i.Ext != ".docx") || IsHtml(i)));
        a.Add(Doc("doc.odt", "Convert to OpenDocument (.odt)", null, OfficeTarget.Odt, i => IsDoc(i, "word") && i.Ext != ".odt"));
        a.Add(Doc("doc.rtf", "Convert to RTF", null, OfficeTarget.Rtf, i => IsDoc(i, "word") && i.Ext != ".rtf"));
        a.Add(Doc("doc.txt", "Convert to plain text", "UTF-8", OfficeTarget.Txt, i => IsDoc(i, "word")));
        a.Add(Doc("doc.html", "Convert to HTML", null, OfficeTarget.Html, i => IsDoc(i, "word")));
        a.Add(Doc("doc.xlsx", "Convert to Excel (.xlsx)", null, OfficeTarget.Xlsx, i => (IsDoc(i, "sheet") && i.Ext != ".xlsx") || IsCsv(i)));
        a.Add(Doc("doc.ods", "Convert to OpenDocument (.ods)", null, OfficeTarget.Ods, i => (IsDoc(i, "sheet") && i.Ext != ".ods") || IsCsv(i)));
        a.Add(Doc("doc.csv", "Convert to CSV", "First sheet · UTF-8", OfficeTarget.Csv, i => IsDoc(i, "sheet")));
        a.Add(Doc("doc.pptx", "Convert to PowerPoint (.pptx)", null, OfficeTarget.Pptx, i => IsDoc(i, "slides") && i.Ext != ".pptx"));
        a.Add(new DropAction
        {
            Id = "doc.compare", Title = "Compare documents…", Detail = "Text changes · side by side", Section = Sections.Document,
            Mode = ActionMode.Batch, NeedsOffice = true, Run = CompareHandlers.Documents,
            Accepts = i => AnyOffice(i) || IsDoc(i, "pdf") || (Usable(i) && i.Kind == FileKind.Text),
            Selection = items => CompareHandlers.ExactlyTwo(items) ?? (items.Any(i => i.Kind == FileKind.Document) ? null : "needs a document"),
            SelectionNote = "exactly 2 files, at least one a document", Params = CompareParams,
        });
        a.Add(Doc("doc.odp", "Convert to OpenDocument (.odp)", null, OfficeTarget.Odp, i => IsDoc(i, "slides") && i.Ext != ".odp"));
        a.Add(new DropAction
        {
            Id = "doc.pdf.merge", Title = "Merge PDFs", Detail = "One PDF, in drop order · needs Poppler", Section = Sections.Document,
            Mode = ActionMode.Batch, RequiredCapability = Capability.Poppler, Run = Handlers.MergePdfs,
            Accepts = i => Usable(i) && IsDoc(i, "pdf"),
            Selection = items => items.Count >= 2 ? null : $"needs at least 2 PDFs ({items.Count} given)",
            SelectionNote = "2 or more files",
        });
        a.Add(new DropAction
        {
            Id = "doc.pdf.pages", Title = "Extract pages…", Detail = "A page range as a new PDF · needs Ghostscript", Section = Sections.Document,
            RequiredCapability = Capability.Ghostscript, Run = Handlers.PdfPages,
            Accepts = i => Usable(i) && IsDoc(i, "pdf"),
            Params = [new("first", "First page", ParamKind.Int, "1", Min: 1, Max: 100000),
                      new("last", "Last page", ParamKind.Int, "0", Min: 0, Max: 100000, Hint: "0 = to the end")],
            PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_pages", ".pdf"),
        });
        a.Add(new DropAction
        {
            // Per-file on purpose: one dropped file offers Print on its own, and a bulk
            // drop runs one job per file in drop order, each with its own result.
            Id = "doc.print", Title = "Print…", Detail = "On the default printer", Section = Sections.Document,
            Run = Handlers.Print,
            Accepts = i => IsDoc(i, "pdf") || IsPrintableDoc(i) || IsStill(i) || IsText(i, ".txt", ".md", ".log", ".csv"),
            Params = [new("copies", "Copies", ParamKind.Int, "1", 1, 10, Hint: "CtxDrop prints each file this number of times")],
        });

        // ── Ebooks (Calibre for convert and metadata; the cover needs no tool) ──
        a.Add(new DropAction
        {
            Id = "ebook.convert", Title = "Convert ebook…", Detail = "To EPUB, MOBI, AZW3, PDF or text · needs Calibre", Section = Sections.Document,
            RequiredCapability = Capability.Calibre, Run = Handlers.ConvertEbook,
            Accepts = IsEbook,
            Params = [new("bookformat", "Format", ParamKind.Choice, "epub",
                Choices: ["epub", "mobi", "azw3", "pdf", "txt"],
                ChoiceLabels: ["EPUB", "MOBI", "AZW3 (Kindle)", "PDF", "Plain text"])],
            PlannedOutput = (i, p) =>
            {
                var format = PStr(p, "bookformat");
                return PlannedName.FromOutput(i, "." + (format is "epub" or "mobi" or "azw3" or "pdf" or "txt" ? format : "epub"), "_converted");
            },
        });
        a.Add(new DropAction
        {
            Id = "ebook.cover", Title = "Extract cover image", Detail = "The book's cover, beside the book", Section = Sections.Document,
            Run = Handlers.ExtractEbookCover,
            Accepts = i => Usable(i) && i.Ext == ".epub",
        });
        a.Add(new DropAction
        {
            Id = "ebook.meta", Title = "Set title and author…", Detail = "Writes a copy with the new values · needs Calibre", Section = Sections.Document,
            RequiredCapability = Capability.Calibre, Run = Handlers.SetEbookMeta,
            Accepts = IsEbook,
            Params = [new("title", "Title", ParamKind.Text, "", Optional: true),
                      new("author", "Author", ParamKind.Text, "", Optional: true)],
            // Neither field set: the handler skips, so there is no output to name.
            PlannedOutput = (i, p) => PStr(p, "title").Trim().Length == 0 && PStr(p, "author").Trim().Length == 0
                ? null
                : PlannedName.FromSuffix(i, "_meta", i.Ext),
        });
        a.Add(new DropAction
        {
            Id = "doc.pdf.annotations", Title = "Export PDF comments and highlights", Detail = "One JSON file with page numbers", Section = Sections.Document,
            Run = Handlers.ExportPdfAnnotations,
            Accepts = i => Usable(i) && IsDoc(i, "pdf"),
            PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_annotations", ".json"),
        });
        a.Add(new DropAction
        {
            MenuPath = ["extract"], Id = "doc.pdf.formfields", Title = "List PDF form fields", Detail = "Save names and types without the answers", Section = Sections.Document,
            Run = PdfFormInventory.Export,
            Accepts = i => Usable(i) && IsDoc(i, "pdf"),
            PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_form_fields", ".json"),
        });
        a.Add(new DropAction
        {
            Id = "doc.pdf.ocr", Title = "OCR PDF…", Detail = "One text file, pages in order · needs Poppler and Tesseract", Section = Sections.Document,
            RequiredCapability = Capability.Poppler, Run = Handlers.OcrPdf,
            Accepts = i => Usable(i) && IsDoc(i, "pdf"),
            Params = [new("lang", "Language", ParamKind.Choice, "eng",
                Choices: ["eng", "deu", "fra", "spa", "ita", "por", "rus", "jpn", "kor", "chi_sim"],
                ChoiceLabels: ["English", "German", "French", "Spanish", "Italian", "Portuguese", "Russian", "Japanese", "Korean", "Chinese (Simplified)"])],
            PlannedOutput = (i, _) => PlannedName.FromOutput(i, ".txt", "_ocr"),
        });

        AddPdfUtilities(a);
        // ── Text and data ────────────────────────────────────────────────────────
        AddPlainTextConversions(a);
        AddNativePdfTextConversion(a);
        AddDelimitedConversions(a);
        AddStructuredConversions(a);
        AddSpreadsheetConversions(a);
        AddXmlConversions(a);
        AddCsvSqliteConversion(a);
        AddTabularJsonConversions(a);
        AddOfflineDataConversions(a);
        a.Add(Text("text.vtt", "Convert to WebVTT (.vtt)", "Subtitles for the web", Handlers.SrtToVtt, i => IsText(i, ".srt"),
            planned: (i, _) => PlannedName.FromOutput(i, ".vtt", "_converted")));
        a.Add(Text("text.srt", "Convert to SubRip (.srt)", "Subtitles for players and editors", Handlers.VttToSrt, i => IsText(i, ".vtt"),
            planned: (i, _) => PlannedName.FromOutput(i, ".srt", "_converted")));
        a.Add(Text("text.json.pretty", "Format JSON", "Indented, readable", (c, ct) => Handlers.Json(c, ct, minify: false), IsJson,
            planned: (i, _) => PlannedName.FromSuffix(i, "_pretty", i.Ext)));
        a.Add(Text("text.json.min", "Minify JSON", "One line, smallest", (c, ct) => Handlers.Json(c, ct, minify: true), IsJson,
            planned: (i, _) => PlannedName.FromSuffix(i, ".min", i.Ext)));
        a.Add(Text("text.csv2json", "Convert CSV to JSON", "First row is the header", Handlers.CsvToJson, IsCsv,
            planned: (i, _) => PlannedName.FromOutput(i, ".json", "_converted")));
        a.Add(Text("text.json2csv", "Convert JSON to CSV", "Array of objects to rows", Handlers.JsonToCsv, IsJson,
            planned: (i, _) => PlannedName.FromOutput(i, ".csv", "_converted")));
        a.Add(Text("text.utf8", "Convert to UTF-8", "Without BOM", Handlers.ToUtf8, i => i.Readable && i.Kind == FileKind.Text && i.Size > 0,
            planned: (i, _) => PlannedName.FromSuffix(i, "_utf8", i.Ext)));
        a.Add(Text("text.lf", "Line endings: LF (Unix)", null, (c, ct) => Handlers.LineEndings(c, ct, "\n", "_lf"), i => i.Readable && i.Kind == FileKind.Text && i.Size > 0,
            planned: (i, _) => PlannedName.FromSuffix(i, "_lf", i.Ext)));
        a.Add(Text("text.crlf", "Line endings: CRLF (Windows)", null, (c, ct) => Handlers.LineEndings(c, ct, "\r\n", "_crlf"), i => i.Readable && i.Kind == FileKind.Text && i.Size > 0,
            planned: (i, _) => PlannedName.FromSuffix(i, "_crlf", i.Ext)));
        bool AnyText(InputItem i) => Usable(i) && i.Kind == FileKind.Text;
        AddTextUtilities(a, AnyText);
        AddContextUtilities(a);
        AddOptionalEngines(a);
        a.Add(Text("text.lines", "Sort and clean lines…", "Sort, remove duplicates, trim, number…", ToolHandlers.Lines, AnyText,
            [new("lines", "Operation", ParamKind.Choice, "sort", Choices: TextTools.LineOps, ChoiceLabels:
                ["Sort A → Z", "Sort Z → A", "Remove duplicate lines", "Reverse order", "Shuffle", "Trim spaces", "Remove empty lines", "Number lines"])],
            planned: (i, p) => PlannedName.FromSuffix(i, "_" + (PStr(p, "lines") is { Length: > 0 } s ? s : "sort"), i.Ext)));
        a.Add(Text("text.filterlines", "Filter lines…", "Plain-line filtering can change JSON/CSV structure", ToolHandlers.FilterLines, AnyText,
            [new("find", "Text to find", ParamKind.Text, "", Optional: true, Hint: "Single-line query; plain-line filtering can change JSON/CSV structure"),
             new("filtermode", "Action", ParamKind.Choice, "keep", Choices: ["keep", "remove"],
                 ChoiceLabels: ["Keep matching lines", "Remove matching lines"]),
             new("matchcase", "Match case", ParamKind.Bool, "false"),
             new("match", "Match", ParamKind.Choice, "literal", Choices: ["literal", "regex"], ChoiceLabels: ["Literal text", "Regular expression (linear time)"])],
            planned: (i, _) => PlannedName.FromSuffix(i, "_filtered", i.Ext)));
        a.Add(Text("text.case", "Change case…", "UPPER, lower, Title, camelCase, snake_case…", ToolHandlers.Case, AnyText,
            [new("case", "Case", ParamKind.Choice, "lower", Choices: TextTools.CaseOps, ChoiceLabels:
                ["UPPER CASE", "lower case", "Title Case", "Sentence case", "camelCase", "PascalCase", "snake_case", "kebab-case"])],
            planned: (i, p) => PlannedName.FromSuffix(i, "_" + (PStr(p, "case") is { Length: > 0 } s ? s : "lower"), i.Ext)));
        a.Add(Text("text.extract", "Extract…", "Emails, links, IP addresses or numbers to a list", ToolHandlers.Extract, AnyText,
            [new("extract", "Find", ParamKind.Choice, "emails", Choices: TextTools.ExtractOps, ChoiceLabels:
                ["Email addresses", "Links (URLs)", "IP addresses", "Numbers"])],
            planned: (i, p) => PlannedName.FromSuffix(i, "_" + (PStr(p, "extract") is { Length: > 0 } s ? s : "emails"), ".txt")));
        a.Add(new DropAction
        {
            Id = "text.compare", Title = "Compare files…", Detail = "Added and removed lines", Section = Sections.Text,
            Mode = ActionMode.Batch, Accepts = AnyText, Run = CompareHandlers.Texts,
            Selection = CompareHandlers.ExactlyTwo, SelectionNote = "exactly 2 files", Params = CompareParams,
        });
        a.Add(Text("text.striphtml", "Strip HTML tags", "Plain text", ToolHandlers.StripHtml, IsHtml,
            planned: (i, _) => PlannedName.FromOutput(i, ".txt", "_text")));
        a.Add(Text("text.stats", "Count words and lines", "Copied to the clipboard", ToolHandlers.Stats, AnyText));
        a.Add(new DropAction
        {
            Id = "playlist.build", Title = "Make playlist (.m3u8)", Section = Sections.Text,
            Detail = "In drop order · names only for one folder, full paths for more folders",
            Mode = ActionMode.Batch, Accepts = i => IsAudio(i) || IsVideo(i), Run = Handlers.BuildPlaylist,
            PlannedOutput = (i, _) => new PlannedName(i.Stem + "_playlist", ".m3u8"),
        });
        a.Add(new DropAction
        {
            Id = "playlist.copy", Title = "Copy playlist files", Section = Sections.Text,
            Detail = "Copies the files a playlist names into one folder",
            Accepts = i => Usable(i) && i.Ext is ".m3u" or ".m3u8", Run = Handlers.CopyPlaylist,
            PlannedOutput = (i, _) => PlannedName.FolderOf(i, "_playlist-files"),
        });

        // ── Archive / Text ───────────────────────────────────────────────────────
        a.Add(new DropAction
        {
            Id = "archive.extract", Title = "Extract here", Detail = "Into a new folder", Section = Sections.Archive,
            Accepts = i => Usable(i) && i.Format == "zip", Run = Handlers.ExtractZip,
            PlannedOutput = (i, _) => PlannedName.FolderOf(i, ""),
        });
        a.Add(new DropAction
        {
            Id = "archive.extracttar", Title = "Extract here", Detail = "Into a new folder", Section = Sections.Archive,
            Accepts = i => Usable(i) && i.Format is "tar" or "gzip", Run = ToolHandlers.ExtractTar,
            // The same branches ToolHandlers.ExtractTar takes: a plain .gz that is not a
            // tar gives one file named by the inner name; a tar gives a folder.
            PlannedOutput = (i, _) => i.Format == "gzip" && i.Ext != ".tgz" && !i.Stem.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)
                ? new PlannedName(Path.GetFileNameWithoutExtension(i.Stem), Path.GetExtension(i.Stem))
                : new PlannedName(i.Stem.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) ? i.Stem[..^4] : i.Stem, "", Folder: true),
        });
        a.Add(new DropAction
        {
            Id = "archive.tar.zip", Title = "Convert TAR to ZIP", Section = Sections.Archive,
            Detail = "Supports uncompressed USTAR files and folders only. Does not copy dates, permissions, or ownership.",
            Accepts = TarToZip.Accepts, Run = TarToZip.Run,
            PlannedOutput = (i, _) => PlannedName.FromOutput(i, ".zip", "_converted"),
        });
        a.Add(new DropAction
        {
            Id = "archive.zip.tar", Title = "Convert ZIP to TAR", Section = Sections.Archive,
            Detail = "Save an uncompressed USTAR from ordinary ZIP files and folders. Names must use ASCII; ZIP metadata is not copied.",
            Accepts = ZipToUstar.Accepts, Run = ZipToUstar.Run,
            Selection = items => items.Count == 1 ? null : "accepts one ZIP archive",
            PlannedOutput = (i, _) => PlannedName.FromOutput(i, ".tar", "_converted"),
        });
        a.Add(new DropAction
        {
            Id = "archive.list", Title = "Copy list of contents", Section = Sections.Archive,
            Accepts = i => Usable(i) && i.Format == "zip", Run = ToolHandlers.ListZip,
        });
        a.Add(new DropAction
        {
            Id = "comic.extract", Title = "Extract comic pages", Detail = "Page images into a new folder", Section = Sections.Archive,
            Accepts = i => Usable(i) && i.Ext == ".cbz", Run = Handlers.ExtractComic,
            PlannedOutput = (i, _) => PlannedName.FolderOf(i, "_pages"),
        });
        a.Add(new DropAction
        {
            Id = "text.notepad", Title = "Open in Notepad", Section = Sections.Text,
            Accepts = i => i.Readable && i.Kind == FileKind.Text,
            Instant = items => { foreach (var i in items.Take(10)) ShellOps.OpenInNotepad(i.Path); },
        });

        // ── Any file ─────────────────────────────────────────────────────────────
        AddShortcutMetadata(a);
        AddFontMetadata(a);
        AddCodeStructure(a);
        a.Add(new DropAction
        {
            Id = MsiPackageSummary.ActionId, Title = "Inspect MSI package", Section = Sections.File,
            Detail = "Save product codes, version, and language. Does not run the installer.",
            Accepts = MsiPackageSummary.Accepts, Run = MsiPackageSummary.Export,
            Selection = items => items.Count > MsiPackageSummary.MaxSelection ? "accepts at most 32 individual MSI files" : null,
            Descriptor = new ActionDescriptor(MsiPackageSummary.ActionId, "Inspect MSI package", Sections.File,
                PackCatalog.PackForSection(Sections.File).Id, [".msi"], Capability.None, ActionKind.Native,
                OutputExtension: "json", NativeHandlerId: MsiPackageSummary.ActionId),
            PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_msi-summary", ".json"),
        });
        bool HasContext(InputItem i) => Usable(i) && ContextObjects.Supports(i);
        a.Add(new DropAction
        {
            Id = "file.context.json", Title = "Extract context (JSON)", Detail = "Review file text before sharing", Section = Sections.File,
            Accepts = HasContext, Run = (c, ct) => Handlers.ExtractContext(c, ct, markdown: false),
            PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_context", ".json"),
        });
        a.Add(new DropAction
        {
            Id = "file.context.md", Title = "Extract context (Markdown)", Detail = "Review file text before sharing", Section = Sections.File,
            Accepts = HasContext, Run = (c, ct) => Handlers.ExtractContext(c, ct, markdown: true),
            PlannedOutput = (i, _) => PlannedName.FromSuffix(i, "_context", ".md"),
        });
        a.Add(new DropAction
        {
            Id = "file.hash", Title = "SHA-256 hash", Detail = "Copied to the clipboard", Section = Sections.File,
            Mode = ActionMode.Batch, Accepts = i => i.Readable, Run = Handlers.Hash,
            TitleForCount = n => n == 1 ? "SHA-256 hash" : $"SHA-256 hashes ({n})",
        });
        a.Add(new DropAction
        {
            Id = "file.checksum", Title = "Checksum…", Detail = "MD5, SHA-1, SHA-512 or CRC-32, copied", Section = Sections.File,
            Mode = ActionMode.Batch, Accepts = i => i.Readable, Run = ToolHandlers.Checksum,
            Params = [new("algo", "Algorithm", ParamKind.Choice, "md5", Choices: FileTools.HashAlgorithms,
                ChoiceLabels: ["SHA-256", "SHA-1", "MD5", "SHA-512", "CRC-32"])],
        });
        a.Add(new DropAction
        {
            Id = "file.manifest", Title = "Save checksum file (.sha256)", Detail = "To verify the files later", Section = Sections.File,
            Mode = ActionMode.Batch, Accepts = i => i.Readable, Run = ToolHandlers.Manifest,
            PlannedOutput = (i, _) => new PlannedName(i.Stem, ".sha256"),
        });
        a.Add(new DropAction
        {
            Id = "checksum.verify", Title = "Verify checksums", Detail = "Compares files with a checksum file", Section = Sections.File,
            Accepts = i => i.Readable && ChecksumFile.AlgorithmForExtension(i.Ext) is not null, Run = Handlers.VerifyChecksum,
        });
        a.Add(new DropAction
        {
            Id = "file.rename", Title = "Rename…", Detail = "Find and replace text in the name · the extension does not change", Section = Sections.File,
            Accepts = Usable, MayTouchInputs = true, Run = Handlers.Rename,
            Params = [new("find", "Find", ParamKind.Text, "", Optional: true), new("replace", "Replace with", ParamKind.Text, "", Optional: true)],
            // The handler's own transform decides; a failed or unchanged rename plans nothing.
            PlannedOutput = (i, p) => FileRename.Transform(i.Stem, PStr(p, "find"), PStr(p, "replace")) is { Ok: true } r
                ? new PlannedName(r.NewStem!, i.Ext)
                : null,
        });
        a.Add(new DropAction
        {
            Id = "file.zip", Title = "Compress to .zip", Section = Sections.File,
            Mode = ActionMode.Batch, Accepts = i => i.Readable, Run = Handlers.Zip,
            TitleForCount = n => n == 1 ? "Compress to .zip" : $"Compress {n} files to one .zip",
            PlannedOutput = (i, _) => new PlannedName(i.Stem, ".zip"),
        });
        a.Add(new DropAction
        {
            Id = "file.targz", Title = "Compress to .tar.gz", Section = Sections.File,
            Mode = ActionMode.Batch, Accepts = i => i.Readable, Run = ToolHandlers.TarGz,
            PlannedOutput = (i, _) => new PlannedName(i.Stem, ".tar.gz"),
        });
        a.Add(new DropAction
        {
            Id = "file.report", Title = "Size report", Detail = "By type, largest files, folders", Section = Sections.File,
            Mode = ActionMode.Batch, Accepts = i => i.Readable, Run = ToolHandlers.Report,
            PlannedOutput = (i, _) => new PlannedName(i.Stem + " size report", ".txt"),
        });
        a.Add(new DropAction
        {
            Id = "folder.compare", Title = "Compare folders…", Detail = "Added, removed and changed files", Section = Sections.File,
            Mode = ActionMode.Batch, Accepts = i => i.Root != null, Run = CompareHandlers.Folders,
            Selection = CompareHandlers.TwoFolders, SelectionNote = "exactly 2 folders",
            Params = [new("content", "Compare file contents (slower)", ParamKind.Bool, "true",
                Hint: "Off: size and modified time only")],
        });
        a.Add(new DropAction
        {
            Id = "file.dupes", Title = "Find duplicate files", Detail = "Lists identical files · does not delete files", Section = Sections.File,
            Mode = ActionMode.Batch, Accepts = i => i.Readable, Run = ToolHandlers.Duplicates,
            PlannedOutput = (i, _) => new PlannedName(i.Stem + " duplicates", ".txt"),
        });
        a.Add(new DropAction
        {
            Id = "file.encode", Title = "Encode or decode…", Detail = "Base64, hex, URL", Section = Sections.File,
            Accepts = Usable, Run = ToolHandlers.Codec,
            Params = [new("codec", "Conversion", ParamKind.Choice, "base64", Choices: TextTools.CodecOps,
                ChoiceLabels: ["Encode Base64", "Decode Base64", "Encode hex", "Decode hex", "Encode URL (%20)", "Decode URL"])],
            // A decode's extension depends on the decoded bytes, so only encodes plan a name.
            PlannedOutput = (i, p) => (PStr(p, "codec") is { Length: > 0 } s ? s : "base64") is var op
                && !op.EndsWith("-decode", StringComparison.Ordinal)
                ? PlannedName.FromSuffix(i, "_" + op, ".txt")
                : null,
        });
        a.Add(new DropAction
        {
            Id = "file.peinfo", Title = "Program details", Detail = "Version, architecture, signature; copied", Section = Sections.File,
            Accepts = i => Usable(i) && i.Ext is ".exe" or ".dll" or ".sys" or ".ocx" or ".scr" or ".cpl", Run = ToolHandlers.PeInfo,
        });
        a.Add(new DropAction
        {
            Id = "file.copypath", Title = "Copy path", Section = Sections.File,
            Instant = items => ShellOps.CopyText(string.Join(Environment.NewLine, items.Select(i => i.Path))),
            TitleForCount = n => n == 1 ? "Copy path" : $"Copy {n} paths",
        });
        a.Add(new DropAction
        {
            Id = "file.copyquoted", Title = "Copy as quoted path", Detail = "For command lines", Section = Sections.File,
            Instant = items => ShellOps.CopyText(string.Join(" ", items.Select(i => "\"" + i.Path + "\""))),
            TitleForCount = n => n == 1 ? "Copy as quoted path" : $"Copy {n} quoted paths",
        });
        a.Add(new DropAction
        {
            Id = "file.copyname", Title = "Copy name", Section = Sections.File,
            Instant = items => ShellOps.CopyText(string.Join(Environment.NewLine, items.Select(i => i.Name))),
            TitleForCount = n => n == 1 ? "Copy name" : $"Copy {n} names",
        });
        a.Add(new DropAction
        {
            Id = "file.reveal", Title = "Show in Explorer", Section = Sections.File,
            Instant = items => PlatformServices.Current.RevealInFileManager(items[0].Path),
        });

        a.Add(new DropAction
        {
            Id = "file.tarbz2", Title = "Compress to .tar.bz2", Section = Sections.File,
            Mode = ActionMode.Batch, Accepts = i => i.Readable && !i.CloudOnly, RequiredCapability = Capability.SevenZip,
            Run = (c, ct) => ToolHandlers.TarWithSevenZip(c, "bzip2", ct),
        });
        a.Add(new DropAction
        {
            Id = "file.tarxz", Title = "Compress to .tar.xz", Section = Sections.File,
            Mode = ActionMode.Batch, Accepts = i => i.Readable && !i.CloudOnly, RequiredCapability = Capability.SevenZip,
            Run = (c, ct) => ToolHandlers.TarWithSevenZip(c, "xz", ct),
        });
        a.Add(new DropAction
        {
            Id = "file.openwith", Title = "Open with…", Section = Sections.File,
            Accepts = i => i.Readable && !i.CloudOnly,
            Selection = items => items.Count == 1 ? null : "Select one local file.",
            Instant = items => ShellOps.OpenWith(items[0].Path),
        });


        // ── Optional tools ───────────────────────────────────────────────────────
        // Descriptor rows for tools CtxDrop locates but never downloads. They are always
        // registered (the localization key set must not depend on the machine); running one
        // without its tool fails with the install hint from `CtxDrop.exe deps`.
        foreach (var row in ExternalActions.OptionalRows)
            // SVG is detected as text, so the ImageMagick row filters by extension only;
            // the 7Z-compress row takes any kind. Both pass a null kind.
            a.Add(ExternalActions.Create(row,
                row.InputExtensions.Contains("*") || row.Id == "image.svg.png" ? null : Sections.KindOf(row.Category)));

        // ── External packs ───────────────────────────────────────────────────────
        // Assemblies from the pack folder (see PackLoader). Invalid packs contribute
        // nothing and surface in `CtxDrop.exe deps` diagnostics instead of failing here.
        var reserved = a.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var pack in PackLoader.Load(s, reserved).Packs)
            foreach (var row in pack.Rows)
                a.Add(ExternalActions.Create(row, Sections.KindOf(row.Category)));

        a.AddRange(CustomActions.Create(s));
        // Saved chains become actions of their own, built from everything above them
        // (a chain's steps can name any plain action, never another chain).
        a.AddRange(ActionChains.Build(s, a));
        ActionPresentation.Validate(a);
        foreach (var action in a) SensitiveParameters.Register(action);
        // Pack filter: every pack is enabled by default; a user can disable one in config.json.
        // Descriptor-driven rows filter by their own pack; hand-written ones by section.
        return a.Where(x => x.Descriptor is { } d
            ? PackCatalog.IsEnabled(d.PackId, s)
            : PackCatalog.IsEnabledForSection(x.Section, s)).ToList();
    }

    // The parameter reads the PlannedOutput delegates use. They mirror JobContext's
    // own reads (Str/Int/Num/Bool) over the resolved values, so a planned name is
    // computed from the parameters exactly as the handler will see them.
    static string PStr(IReadOnlyDictionary<string, string> p, string key) =>
        p.TryGetValue(key, out var v) ? v : "";
    static int PInt(IReadOnlyDictionary<string, string> p, string key, int fallback) =>
        int.TryParse(PStr(p, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;
    static double PNum(IReadOnlyDictionary<string, string> p, string key, double fallback) =>
        double.TryParse(PStr(p, key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
    static bool PBool(IReadOnlyDictionary<string, string> p, string key) => PStr(p, key) == "true";

    /// <summary>
    /// The planned name of a resize-family action. The header probe gives the size
    /// the handler's decode gives (EXIF orientation applied, as LoadGdi applies it),
    /// the family's own size rule gives the result size, and the name follows. A
    /// resize that changes nothing plans no output — the handler skips it — and a
    /// file the probe cannot read plans nothing either.
    /// </summary>
    static Func<InputItem, IReadOnlyDictionary<string, string>, PlannedName?> ResizePlan(
        Func<int, int, (int W, int H)> size) => (i, _) =>
    {
        if (!i.GdiDecodable || ImageOps.TryProbeSize(i.Path) is not { } s) return null;
        var (w0, h0) = ImageOps.ReadOrientation(i.Path) is >= 5 and <= 8 ? (s.H, s.W) : (s.W, s.H);
        var (w, h) = size(w0, h0);
        return (w, h) == (w0, h0) ? null : PlannedName.FromSuffix(i, $"_{w}x{h}", ImageOps.KeepExt(i));
    };

    static DropAction Video(string id, string title, string? detail, Func<JobContext, CancellationToken, Task> run,
        IReadOnlyList<ParamDef>? ps = null, Func<InputItem, bool>? accepts = null, bool sample = false,
        Func<InputItem, IReadOnlyDictionary<string, string>, PlannedName?>? planned = null) => new()
    {
        Id = id, Title = title, Detail = detail, Section = Sections.Video, Run = run,
        Accepts = accepts ?? IsVideo, NeedsFfmpeg = Always, Params = ps ?? [], SampleCapable = sample,
        PlannedOutput = planned,
    };

    static DropAction Image(string id, string title, string? detail, Func<JobContext, CancellationToken, Task> run,
        Func<InputItem, bool>? extra = null, IReadOnlyList<ParamDef>? ps = null, Func<InputItem, bool>? ffmpeg = null,
        object[]? detailArgs = null, bool sample = false,
        Func<InputItem, IReadOnlyDictionary<string, string>, PlannedName?>? planned = null) => new()
    {
        Id = id, MenuAliasOf = ActionPresentation.AliasOf(id), Title = title, Detail = detail, DetailArgs = detailArgs, Section = Sections.Image, Run = run,
        Accepts = i => IsStill(i) && (extra?.Invoke(i) ?? true),
        NeedsFfmpeg = ffmpeg ?? NotGdi, Params = ps ?? [], SampleCapable = sample,
        PlannedOutput = planned,
    };

    static DropAction Doc(string id, string title, string? detail, OfficeTarget target, Func<InputItem, bool> accepts) => new()
    {
        Id = id, Title = title, Detail = detail, Section = Sections.Document,
        Accepts = accepts, NeedsOffice = true, Run = (c, ct) => Handlers.OfficeConvert(c, ct, target),
        PlannedOutput = (i, _) => PlannedName.FromOutput(i, target.Ext, "_converted"),
    };

    static DropAction Text(string id, string title, string? detail, Func<JobContext, CancellationToken, Task> run,
        Func<InputItem, bool> accepts, IReadOnlyList<ParamDef>? ps = null,
        Func<InputItem, IReadOnlyDictionary<string, string>, PlannedName?>? planned = null) => new()
    {
        Id = id, MenuAliasOf = ActionPresentation.AliasOf(id), Title = title, Detail = detail, Section = Sections.Text, Run = run, Accepts = accepts, Params = ps ?? [],
        PlannedOutput = planned,
    };

    static DropAction Audio(string id, string title, string? detail, Func<JobContext, CancellationToken, Task> run,
        Func<InputItem, bool>? accepts = null, IReadOnlyList<ParamDef>? ps = null,
        Func<InputItem, IReadOnlyDictionary<string, string>, PlannedName?>? planned = null) => new()
    {
        Id = id, Title = title, Detail = detail, Section = Sections.Audio, Run = run,
        Accepts = accepts ?? IsAudio, NeedsFfmpeg = Always, Params = ps ?? [],
        PlannedOutput = planned,
    };
}

public static class CustomActions
{
    public static IEnumerable<DropAction> Create(Settings s)
    {
        for (int idx = 0; idx < s.CustomActions.Count; idx++)
        {
            var def = s.CustomActions[idx];
            if (string.IsNullOrWhiteSpace(def.Title) || string.IsNullOrWhiteSpace(def.Exe)) continue;
            yield return new DropAction
            {
                Id = $"custom.{idx}",
                Title = def.Title,
                Detail = Path.GetFileName(def.Exe),
                Section = Sections.Custom,
                Accepts = i => i.Readable && Matches(def.AppliesTo, i),
                // A custom action hands the file to an outside program, which may rewrite it
                // in place — the runner backs the input up first so the run can be undone.
                MayTouchInputs = true,
                Run = (c, ct) => Handlers.Custom(c, ct, def),
                // The same naming rule Handlers.Custom applies: an in-place run (no output
                // extension in the definition) has no output name to plan.
                PlannedOutput = def.OutputExt == ""
                    ? null
                    : (i, _) => PlannedName.FromSuffix(i, def.OutputSuffix,
                        string.IsNullOrWhiteSpace(def.OutputExt) ? i.Ext : "." + def.OutputExt.Trim().TrimStart('.')),
            };
        }
    }

    public static bool Matches(IReadOnlyList<string> appliesTo, InputItem i)
    {
        if (appliesTo.Count == 0) return true;
        foreach (var raw in appliesTo)
        {
            var t = raw.Trim().ToLowerInvariant();
            if (t is "any" or "*") return true;
            if (t.StartsWith('.') && t == i.Ext) return true;
            if (Enum.TryParse<FileKind>(t, ignoreCase: true, out var k) && k == i.Kind) return true;
        }
        return false;
    }
}
