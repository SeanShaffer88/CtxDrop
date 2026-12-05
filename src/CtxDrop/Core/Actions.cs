namespace CtxDrop.Core;

public enum ActionMode { PerFile, Batch }

public sealed class DropAction
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Section { get; init; }
    /// <summary>English detail line; a format string when <see cref="DetailArgs"/> is set (so translations keep the values).</summary>
    public string? Detail { get; init; }
    public object[]? DetailArgs { get; init; }
    public string? DetailText => Detail is null || DetailArgs is null ? Detail : string.Format(CultureInfo.InvariantCulture, Detail, DetailArgs);
    public Func<InputItem, bool> Accepts { get; init; } = _ => true;
    public Func<InputItem, bool> NeedsFfmpeg { get; init; } = _ => false;
    public IReadOnlyList<ParamDef> Params { get; init; } = [];
    public ActionMode Mode { get; init; } = ActionMode.PerFile;

    /// <summary>Background work that produces files (or clipboard text).</summary>
    public Func<JobContext, CancellationToken, Task>? Run { get; init; }

    /// <summary>Immediate UI-thread work (copy path, reveal). The menu closes afterwards.</summary>
    public Action<IReadOnlyList<InputItem>>? Instant { get; init; }

    public Func<int, string>? TitleForCount { get; init; }
    public string TitleFor(int n) => TitleForCount?.Invoke(n) ?? Title;
}

public static class Sections
{
    public const string Video = "Video", Image = "Image", Audio = "Audio", Archive = "Archive",
        Text = "Text", Custom = "Custom", File = "File";

    public static FileKind? KindOf(string section) => section switch
    {
        Video => FileKind.Video, Image => FileKind.Image, Audio => FileKind.Audio,
        Archive => FileKind.Archive, Text => FileKind.Text, _ => null,
    };

    /// <summary>Kind sections ordered by how many dropped items they cover, then Custom, then File.</summary>
    public static List<string> Ordered(IReadOnlyList<InputItem> items)
    {
        string[] kinds = [Video, Image, Audio, Archive, Text];
        var ordered = kinds
            .Select((s, i) => (s, i, n: items.Count(x => x.Kind == KindOf(s))))
            .OrderByDescending(t => t.n).ThenBy(t => t.i)
            .Select(t => t.s).ToList();
        ordered.Add(Custom);
        ordered.Add(File);
        return ordered;
    }
}

public static class ActionRegistry
{
    static bool Usable(InputItem i) => i.Readable && i.Size > 0;
    static bool IsVideo(InputItem i) => Usable(i) && i.Kind == FileKind.Video;
    static bool IsAudio(InputItem i) => Usable(i) && i.Kind == FileKind.Audio;
    static bool IsStill(InputItem i) => Usable(i) && i.Kind == FileKind.Image && !i.Animated;
    static bool IsAnimatedGif(InputItem i) => Usable(i) && i.Kind == FileKind.Image && i.Animated;
    static readonly Func<InputItem, bool> Always = _ => true;
    static readonly Func<InputItem, bool> NotGdi = i => !i.GdiDecodable;

    static ParamDef Start => new("start", "Start time", ParamKind.Time, "0", Hint: "e.g. 0:05 or 12.5");

    public static List<DropAction> Create(Settings s)
    {
        var a = new List<DropAction>();

        // ── Video ────────────────────────────────────────────────────────────────
        a.Add(Video("video.gif", "Make GIF", "15 fps · 480 px wide", (c, ct) => Handlers.Gif(c, ct, 15, 480, null, null)));
        a.Add(Video("video.gif.small", "Make small GIF", "10 fps · 320 px wide", (c, ct) => Handlers.Gif(c, ct, 10, 320, null, null)));
        a.Add(Video("video.gif.custom", "Make GIF…", "Choose fps, width and clip",
            (c, ct) => Handlers.Gif(c, ct, c.Int("fps", 15), c.Int("width", 480), c.Time("start"), c.Time("length")),
            [
                new("fps", "Frames per second", ParamKind.Int, "15", 1, 60),
                new("width", "Width in px (0 = original)", ParamKind.Int, "480", 0, 7680),
                Start,
                new("length", "Length in seconds", ParamKind.Time, "", Optional: true, Hint: "blank = to the end"),
            ]));
        a.Add(Video("video.mp4", "Convert to MP4", "H.264 · plays everywhere", (c, ct) => Handlers.H264(c, ct, 23, 0, null)));
        a.Add(Video("video.compress", "Compress for sharing", "≤ 1280 px · smaller file", (c, ct) => Handlers.H264(c, ct, 28, 1280, "_small")));
        a.Add(Video("video.webm", "Convert to WebM", "VP9 + Opus", Handlers.WebM));
        a.Add(Video("video.mkv", "Remux to MKV", "No re-encode · fast", Handlers.Remux, accepts: i => IsVideo(i) && i.Format != "mkv"));
        a.Add(Video("video.mp3", "Extract audio (MP3)", null, (c, ct) => Handlers.ExtractAudio(c, ct, ".mp3")));
        a.Add(Video("video.wav", "Extract audio (WAV)", null, (c, ct) => Handlers.ExtractAudio(c, ct, ".wav")));
        a.Add(Video("video.mute", "Remove audio", "No re-encode", Handlers.Mute));
        a.Add(Video("video.trim", "Trim…", "Cut a clip by time", Handlers.TrimVideo,
            [
                Start,
                new("end", "End time", ParamKind.Time, "", Optional: true, Hint: "blank = to the end"),
                new("precise", "Frame-accurate (re-encodes to MP4)", ParamKind.Bool, "true"),
            ]));
        a.Add(Video("video.still", "Save a frame as PNG…", null, Handlers.Still,
            [new("at", "Time", ParamKind.Time, "0", Hint: "e.g. 1:23")]));
        a.Add(Video("video.frames", "Extract frames…", "PNG sequence into a folder", Handlers.Frames,
            [new("fps", "Frames per second", ParamKind.Number, "1", 0.01, 120)]));

        // ── Image ────────────────────────────────────────────────────────────────
        a.Add(Image("image.png", "Convert to PNG", null, (c, ct) => Handlers.ConvertImage(c, ct, "png"), i => i.Format != "png"));
        a.Add(Image("image.jpg", "Convert to JPG", "Quality {0}", (c, ct) => Handlers.ConvertImage(c, ct, "jpeg"), i => i.Format != "jpeg", detailArgs: [s.JpegQuality]));
        a.Add(Image("image.webp", "Convert to WebP", "Quality 85", (c, ct) => Handlers.ConvertImage(c, ct, "webp"), i => i.Format != "webp", ffmpeg: Always));
        a.Add(Image("image.half", "Resize to 50%", null, (c, ct) => Handlers.Resize(c, ct, (w, h) => ImageOps.ScalePercent(w, h, 50))));
        a.Add(Image("image.fit1920", "Fit within 1920 px", "Never upscales", (c, ct) => Handlers.Resize(c, ct, (w, h) => ImageOps.FitWithin(w, h, 1920, 1920))));
        a.Add(Image("image.fit1280", "Fit within 1280 px", "Never upscales", (c, ct) => Handlers.Resize(c, ct, (w, h) => ImageOps.FitWithin(w, h, 1280, 1280))));
        a.Add(Image("image.resize", "Resize…", "By percent or max size", Handlers.ResizeCustom, null,
            [
                new("percent", "Scale %", ParamKind.Number, "100", 1, 1000, Hint: "used when the box sizes are 0"),
                new("maxw", "Max width (0 = any)", ParamKind.Int, "0", 0, 65535),
                new("maxh", "Max height (0 = any)", ParamKind.Int, "0", 0, 65535),
            ]));
        a.Add(Image("image.compress", "Compress (JPG)", "Quality 75 · max 2560 px", Handlers.CompressImage));
        a.Add(Image("image.strip", "Strip metadata", "Removes EXIF/GPS · lossless for JPG/PNG", Handlers.StripMetadata, i => i.GdiDecodable, ffmpeg: _ => false));
        a.Add(Image("image.rotcw", "Rotate 90° clockwise", null, (c, ct) => Handlers.Rotate(c, ct, RotateFlipType.Rotate90FlipNone, "_rotated")));
        a.Add(Image("image.rotccw", "Rotate 90° counter-clockwise", null, (c, ct) => Handlers.Rotate(c, ct, RotateFlipType.Rotate270FlipNone, "_rotated")));
        a.Add(Image("image.flip", "Flip horizontally", null, (c, ct) => Handlers.Rotate(c, ct, RotateFlipType.RotateNoneFlipX, "_flipped")));
        a.Add(Image("image.thumb", "Thumbnail (256 px)", null, Handlers.Thumbnail));
        a.Add(Image("image.ico", "Make .ico icon", "16–256 px sizes", (c, ct) => Handlers.ConvertImage(c, ct, "ico"), i => i.Format != "ico"));
        a.Add(new DropAction
        {
            Id = "image.gif2mp4", Title = "Animated GIF to MP4", Detail = "Much smaller, same look", Section = Sections.Image,
            Accepts = IsAnimatedGif, NeedsFfmpeg = Always, Run = Handlers.GifToMp4,
        });

        // ── Audio ────────────────────────────────────────────────────────────────
        foreach (var (ext, label) in new[] { (".mp3", "MP3"), (".m4a", "M4A (AAC)"), (".wav", "WAV"), (".flac", "FLAC"), (".ogg", "OGG Vorbis") })
        {
            var e = ext;
            a.Add(Audio($"audio{e}", $"Convert to {label}", null, (c, ct) => Handlers.ConvertAudio(c, ct, e),
                accepts: i => IsAudio(i) && !string.Equals(i.Ext, e, StringComparison.OrdinalIgnoreCase)));
        }
        a.Add(Audio("audio.normalize", "Normalize loudness", "EBU R128 · −16 LUFS", Handlers.Normalize));
        a.Add(Audio("audio.trim", "Trim…", "Cut a segment by time", Handlers.TrimAudio,
            ps: [Start, new("end", "End time", ParamKind.Time, "", Optional: true, Hint: "blank = to the end")]));

        // ── Archive / Text ───────────────────────────────────────────────────────
        a.Add(new DropAction
        {
            Id = "archive.extract", Title = "Extract here", Detail = "Into a new folder", Section = Sections.Archive,
            Accepts = i => Usable(i) && i.Format == "zip", Run = Handlers.ExtractZip,
        });
        a.Add(new DropAction
        {
            Id = "text.notepad", Title = "Open in Notepad", Section = Sections.Text,
            Accepts = i => i.Readable && i.Kind == FileKind.Text,
            Instant = items => { foreach (var i in items.Take(10)) ShellOps.OpenInNotepad(i.Path); },
        });

        // ── Any file ─────────────────────────────────────────────────────────────
        a.Add(new DropAction
        {
            Id = "file.hash", Title = "SHA-256 hash", Detail = "Copied to the clipboard", Section = Sections.File,
            Mode = ActionMode.Batch, Accepts = i => i.Readable, Run = Handlers.Hash,
            TitleForCount = n => n == 1 ? "SHA-256 hash" : $"SHA-256 hashes ({n})",
        });
        a.Add(new DropAction
        {
            Id = "file.zip", Title = "Compress to .zip", Section = Sections.File,
            Mode = ActionMode.Batch, Accepts = i => i.Readable, Run = Handlers.Zip,
            TitleForCount = n => n == 1 ? "Compress to .zip" : $"Compress {n} files to one .zip",
        });
        a.Add(new DropAction
        {
            Id = "file.copypath", Title = "Copy path", Section = Sections.File,
            Instant = items => ShellOps.CopyText(string.Join(Environment.NewLine, items.Select(i => i.Path))),
            TitleForCount = n => n == 1 ? "Copy path" : $"Copy {n} paths",
        });
        a.Add(new DropAction
        {
            Id = "file.reveal", Title = "Show in Explorer", Section = Sections.File,
            Instant = items => ShellOps.Reveal(items[0].Path),
        });

        a.AddRange(CustomActions.Create(s));
        return a;
    }

    static DropAction Video(string id, string title, string? detail, Func<JobContext, CancellationToken, Task> run,
        IReadOnlyList<ParamDef>? ps = null, Func<InputItem, bool>? accepts = null) => new()
    {
        Id = id, Title = title, Detail = detail, Section = Sections.Video, Run = run,
        Accepts = accepts ?? IsVideo, NeedsFfmpeg = Always, Params = ps ?? [],
    };

    static DropAction Image(string id, string title, string? detail, Func<JobContext, CancellationToken, Task> run,
        Func<InputItem, bool>? extra = null, IReadOnlyList<ParamDef>? ps = null, Func<InputItem, bool>? ffmpeg = null,
        object[]? detailArgs = null) => new()
    {
        Id = id, Title = title, Detail = detail, DetailArgs = detailArgs, Section = Sections.Image, Run = run,
        Accepts = i => IsStill(i) && (extra?.Invoke(i) ?? true),
        NeedsFfmpeg = ffmpeg ?? NotGdi, Params = ps ?? [],
    };

    static DropAction Audio(string id, string title, string? detail, Func<JobContext, CancellationToken, Task> run,
        Func<InputItem, bool>? accepts = null, IReadOnlyList<ParamDef>? ps = null) => new()
    {
        Id = id, Title = title, Detail = detail, Section = Sections.Audio, Run = run,
        Accepts = accepts ?? IsAudio, NeedsFfmpeg = Always, Params = ps ?? [],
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
                Run = (c, ct) => Handlers.Custom(c, ct, def),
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
