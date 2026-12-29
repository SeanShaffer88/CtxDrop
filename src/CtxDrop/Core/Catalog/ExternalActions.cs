namespace CtxDrop.Core;

/// <summary>
/// Turns an external-CLI <see cref="ActionDescriptor"/> into a runnable <see cref="DropAction"/>.
/// Execution goes through the normal pipeline - <see cref="JobRunner"/> reserves the output,
/// the tool writes the temp path, and the result is only committed on success. FFmpeg rows run
/// through <see cref="Ffmpeg.RunAsync"/> (progress + stall watchdog); every other tool runs
/// through <see cref="ProcessRunner"/> directly, resolved by <see cref="ToolResolver"/>.
/// </summary>
public static class ExternalActions
{
    /// <summary>Creates the registry action for one external descriptor. A null <paramref name="kind"/> accepts any file kind.</summary>
    public static DropAction Create(ActionDescriptor d, FileKind? kind)
    {
        return new DropAction
        {
            Id = d.Id,
            Title = d.DisplayName,
            Section = d.Category,
            Descriptor = d,
            Params = d.Params ?? [],
            RequiredCapability = d.Requires,
            Accepts = i => i.Readable && i.Size > 0
                && (kind is null || i.Kind == kind.Value)
                && (d.InputExtensions.Contains("*") || d.InputExtensions.Contains(i.Ext))
                && (d.OutputIsFolder || d.AllowSameExtension
                    || !string.Equals("." + d.OutputExtension, i.Ext, StringComparison.OrdinalIgnoreCase)),
            NeedsFfmpeg = _ => d.Requires == Capability.Ffmpeg,
            NeedsOffice = d.Requires == Capability.LibreOffice,
            Run = (c, ct) => RunAsync(d, c, ct),
            // The same naming RunAsync applies, on both its branches.
            PlannedOutput = (i, _) => d.OutputIsFolder
                ? PlannedName.FolderOf(i, "_extracted")
                : PlannedName.FromOutput(i, "." + d.OutputExtension, "_converted"),
        };
    }

    private static async Task RunAsync(ActionDescriptor d, JobContext c, CancellationToken ct)
    {
        // Direct handler callers must also stop before tool resolution or output reservation.
        if (ArchiveExtractionGate.IsBlocked(d.Id))
            throw new ToolException(ArchiveExtractionGate.Reason);
        if (d.Requires == Capability.Ffmpeg)
        {
            if (d.Id == "image.avif")
            {
                if (c.Items.Count != 1) throw new ToolException("AVIF conversion requires exactly one input per invocation.");
                using var avifInput = await ExternalActionInput.CreateAsync(d, c.Item.Path, ct).ConfigureAwait(false);
                var target = c.NewOutput("." + d.OutputExtension, "_converted");
                var arguments = ActionTemplate.Resolve(d, avifInput.Path, target.TempPath, c.Params, c.Item.Path).ToList();
                arguments.InsertRange(0, ["-protocol_whitelist", "file", "-f", avifInput.ImageDemuxer!, "-threads", "1"]);
                arguments.InsertRange(arguments.Count - 1, ["-threads", "1"]);
                await Ffmpeg.RunAsync(c.FfmpegExe, arguments, c.Progress, ct).ConfigureAwait(false);
                return;
            }
            var ffmpegOut = c.NewOutput("." + d.OutputExtension, "_converted");
            var ffmpegArgv = ActionTemplate.Resolve(d, c.Item.Path, ffmpegOut.TempPath, c.Params);
            // Ffmpeg.RunAsync adds its own prefix (-hide_banner -nostdin -y -progress ...).
            await Ffmpeg.RunAsync(c.FfmpegExe, ffmpegArgv, c.Progress, ct).ConfigureAwait(false);
            return;
        }

        var dep = ToolCatalog.For(d.Requires);
        var exe = (d.ExeName is { } sibling ? ToolResolver.ResolveSibling(d.Requires, c.Settings, sibling)
                                             : ToolResolver.Resolve(d.Requires, c.Settings))
            ?? throw new ToolException(
                $"'{d.DisplayName}' needs {dep?.DisplayName ?? d.Requires.ToString()}, which is not on this computer. " +
                (dep?.WingetId is { } w ? $"Install it with: winget install {w} — or run 'CtxDrop.exe deps' for all tools." : "Run 'CtxDrop.exe deps' for details."));

        var output = d.OutputIsFolder
            ? c.NewFolder("_extracted")
            : c.NewOutput("." + d.OutputExtension, "_converted");
        var argv = ActionTemplate.Resolve(d, c.Item.Path, output.TempPath, c.Params);
        var result = await ProcessRunner.RunAsync(exe, argv, null, null, null, ct,
            limits: d.Id == "text.md.epub" ? new ProcessLimits(TimeSpan.FromMinutes(2), 1024 * 1024, 64 * 1024) : null).ConfigureAwait(false);
        // This receipt check remains mandatory if the archive route is requalified;
        // a partial folder after a warning or CRC error is never success.
        if (ArchiveExtractionGate.IsExtraction(d.Id))
            ArchiveExtractionGate.RequireCompleteProcess(result, ct);
        if (result.ExitCode != 0)
        {
            // Preserve the older warning-output policy for unrelated conversions.
            // Extraction and EPUB do not accept partial output on a nonzero exit.
            if (d.Id != "text.md.epub" && !ArchiveExtractionGate.IsExtraction(d.Id) && OutputProduced(output.TempPath, d.OutputIsFolder)) { Log.Info($"{dep?.DisplayName} exited {result.ExitCode} but produced output for {d.Id}"); return; }
            var tail = result.StderrTail.Count > 0 ? string.Join(" ", result.StderrTail.TakeLast(3)) : "no details";
            throw new ToolException($"{dep?.DisplayName} failed (exit {result.ExitCode}): {tail}");
        }
    }

    private static bool OutputProduced(string path, bool folder) =>
        folder
            ? Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any()
            : File.Exists(path) && new FileInfo(path).Length > 0;

    private static readonly ParamDef Bitrate = new("bitrate", "Bitrate", ParamKind.Choice, "128k",
        Choices: ["64k", "96k", "128k", "160k", "192k", "256k"]);

    /// <summary>
    /// The descriptor rows added by the catalog overlay. Both use the Opus codec path that
    /// <see cref="FfArgs.AudioCodec"/> already supported but no menu action exposed.
    /// </summary>
    public static IReadOnlyList<ActionDescriptor> ExtraRows { get; } =
    [
        new("audio.opus", "Convert to OPUS", Sections.Audio, "media",
            [".mp3", ".wav", ".flac", ".ogg", ".oga", ".m4a", ".m4b", ".aac", ".wma", ".aif", ".aiff", ".mka", ".weba"],
            Capability.Ffmpeg, ActionKind.ExternalCli,
            Argv: ["-i", "{in}", "-map", "0:a:0", "-vn", "-c:a", "libopus", "-b:a", "{opt.bitrate:128k}", "{out}"],
            OutputExtension: "opus", Subcategory: "Convert", Params: [Bitrate]),
        new("video.opus", "Extract audio (OPUS)", Sections.Video, "media",
            [".mp4", ".m4v", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".flv", ".mpg", ".mpeg", ".m2ts", ".mts"],
            Capability.Ffmpeg, ActionKind.ExternalCli,
            Argv: ["-i", "{in}", "-map", "0:a:0", "-vn", "-c:a", "libopus", "-b:a", "{opt.bitrate:128k}", "{out}"],
            OutputExtension: "opus", Subcategory: "Extract", Params: [Bitrate]),
    ];

    /// <summary>
    /// More FFmpeg rows in the media pack: standard filters and the AAC encoder that the
    /// hand-written registry never exposed. Registered beside the Opus rows in
    /// <see cref="ActionRegistry"/>.
    /// </summary>
    public static IReadOnlyList<ActionDescriptor> MoreRows { get; } =
    [
        new("video.reverse", "Reverse video", Sections.Video, "media",
            [".mp4", ".m4v", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".flv", ".mpg", ".mpeg", ".m2ts", ".mts"],
            Capability.Ffmpeg, ActionKind.ExternalCli,
            Argv: ["-i", "{in}", "-vf", "reverse", "-af", "areverse", "{out}"],
            OutputExtension: "mp4", Subcategory: "Effects"),
        new("video.denoise", "Reduce noise", Sections.Video, "media",
            [".mp4", ".m4v", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".flv", ".mpg", ".mpeg", ".m2ts", ".mts"],
            Capability.Ffmpeg, ActionKind.ExternalCli,
            Argv: ["-i", "{in}", "-vf", "hqdn3d", "{out}"],
            OutputExtension: "mp4", Subcategory: "Effects"),
        new("video.aac", "Extract audio (AAC)", Sections.Video, "media",
            [".mp4", ".m4v", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".flv", ".mpg", ".mpeg", ".m2ts", ".mts"],
            Capability.Ffmpeg, ActionKind.ExternalCli,
            Argv: ["-i", "{in}", "-map", "0:a:0", "-vn", "-c:a", "aac", "-b:a", "{opt.bitrate:128k}", "{out}"],
            OutputExtension: "m4a", Subcategory: "Extract", Params: [Bitrate]),
        new("audio.reverse", "Reverse audio", Sections.Audio, "media",
            [".wav", ".flac", ".ogg", ".oga", ".m4a", ".m4b", ".aac", ".wma", ".aif", ".aiff", ".mka", ".weba", ".opus"],
            Capability.Ffmpeg, ActionKind.ExternalCli,
            Argv: ["-i", "{in}", "-af", "areverse", "{out}"],
            OutputExtension: "mp3", Subcategory: "Effects"),
        new("audio.speed", "Change speed…", Sections.Audio, "media",
            [".wav", ".flac", ".ogg", ".oga", ".m4a", ".m4b", ".aac", ".wma", ".aif", ".aiff", ".mka", ".weba", ".opus"],
            Capability.Ffmpeg, ActionKind.ExternalCli,
            Argv: ["-i", "{in}", "-af", "atempo={opt.tempo:1.5}", "{out}"],
            OutputExtension: "mp3", Subcategory: "Effects",
            Params: [new("tempo", "Speed", ParamKind.Choice, "1.5",
                Choices: ["0.5", "0.75", "1.25", "1.5", "2.0"],
                ChoiceLabels: ["0.5× (half speed)", "0.75×", "1.25×", "1.5×", "2× (double speed)"])]),
    ];

    /// <summary>
    /// Depth rows for the v0.8.0 per-type pass: the everyday gaps the major types still had —
    /// a volume control for audio and AVIF for stills. Same FFmpeg descriptor machinery as the
    /// Opus rows; no new handlers needed.
    /// </summary>
    public static IReadOnlyList<ActionDescriptor> DepthRows { get; } =
    [
        new("audio.volume", "Change volume…", Sections.Audio, "media",
            [".mp3", ".wav", ".flac", ".ogg", ".oga", ".m4a", ".m4b", ".aac", ".wma", ".aif", ".aiff", ".mka", ".weba", ".opus"],
            Capability.Ffmpeg, ActionKind.ExternalCli,
            Argv: ["-i", "{in}", "-af", "volume={opt.gain:1.5}", "{out}"],
            OutputExtension: "mp3", Subcategory: "Effects", AllowSameExtension: true,
            Params: [new("gain", "Volume", ParamKind.Choice, "1.5",
                Choices: ["0.5", "0.75", "1.5", "2.0"],
                ChoiceLabels: ["Half volume", "Quieter (75%)", "Louder (150%)", "Double volume"])]),
        new("image.avif", "Convert to AVIF", Sections.Image, "media",
            [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp"],
            Capability.Ffmpeg, ActionKind.ExternalCli,
            Argv: ["-i", "{in}", "-frames:v", "1", "-c:v", "libaom-av1", "-crf", "{opt.quality:30}",
                   "-b:v", "0", "-cpu-used", "6", "-pix_fmt", "yuv420p", "{out}"],
            OutputExtension: "avif", Subcategory: "Convert",
            Params: [new("quality", "Quality", ParamKind.Choice, "30",
                Choices: ["24", "30", "36"],
                ChoiceLabels: ["High (larger file)", "Balanced", "Small file"])]),
    ];

    /// <summary>
    /// Rows backed by optional, locate-only tools (see <see cref="ToolCatalog"/>). Every argv
    /// template follows the tool's documented CLI: ImageMagick converts by output extension,
    /// 7-Zip takes the archive name before the input, Pandoc uses -o, Tesseract appends .txt
    /// to the output stem (hence {outstem}), ExifTool writes with -o, Poppler takes the output
    /// file as its last argument, Calibre is input-then-output, and Ghostscript needs
    /// -sOutputFile as a single token.
    /// </summary>
    public static IReadOnlyList<ActionDescriptor> OptionalRows { get; } =
    [
        new("image.svg.png", "SVG to PNG (ImageMagick)", Sections.Image, "optional",
            [".svg"], Capability.ImageMagick, ActionKind.ExternalCli,
            Argv: ["{in}", "{out}"], OutputExtension: "png", Subcategory: "Convert"),
        new("archive.7z", "Compress to 7Z (7-Zip)", Sections.Archive, "optional",
            ["*"], Capability.SevenZip, ActionKind.ExternalCli,
            Argv: ["a", "-t7z", "{out}", "{in}"], OutputExtension: "7z", Subcategory: "Create"),
        new("archive.extract7z", "Extract with 7-Zip", Sections.Archive, "optional",
            [".7z", ".rar", ".zst", ".zip", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".iso"],
            Capability.SevenZip, ActionKind.ExternalCli,
            Argv: ["x", "-y", "{in}", "-o{out}"], OutputIsFolder: true, Subcategory: "Extract"),
        new("text.md.docx", "Markdown to DOCX (Pandoc)", Sections.Text, "optional",
            [".md", ".markdown"], Capability.Pandoc, ActionKind.ExternalCli,
            Argv: ["{in}", "-o", "{out}"], OutputExtension: "docx", Subcategory: "Convert"),
        new("text.md.html", "Markdown to HTML (Pandoc)", Sections.Text, "optional",
            [".md", ".markdown"], Capability.Pandoc, ActionKind.ExternalCli,
            Argv: ["{in}", "--standalone", "-o", "{out}"], OutputExtension: "html", Subcategory: "Convert"),
        new("text.md.epub", "Markdown to EPUB (Pandoc)", Sections.Text, "optional",
            [".md", ".markdown"], Capability.Pandoc, ActionKind.ExternalCli,
            Argv: ["{in}", "--from=commonmark", "--to=epub3", "--standalone", "--metadata=title:{basename}", "--sandbox", "--fail-if-warnings", "-o", "{out}"], OutputExtension: "epub", Subcategory: "Convert"),
        new("doc.docx.md", "DOCX to Markdown (Pandoc)", Sections.Document, "optional",
            [".docx"], Capability.Pandoc, ActionKind.ExternalCli,
            Argv: ["{in}", "-o", "{out}"], OutputExtension: "md", Subcategory: "Convert"),
        new("text.html.md", "HTML to Markdown (Pandoc)", Sections.Text, "optional",
            [".html", ".htm"], Capability.Pandoc, ActionKind.ExternalCli,
            Argv: ["{in}", "-o", "{out}"], OutputExtension: "md", Subcategory: "Convert"),
        new("image.ocr", "OCR to text (Tesseract)", Sections.Image, "optional",
            [".png", ".jpg", ".jpeg", ".tif", ".tiff", ".bmp", ".webp"],
            Capability.Tesseract, ActionKind.ExternalCli,
            Argv: ["{in}", "{outstem}", "-l", "{opt.lang:eng}"], OutputExtension: "txt", Subcategory: "Extract",
            Params: [new("lang", "Language", ParamKind.Choice, "eng",
                Choices: ["eng", "deu", "fra", "spa", "ita", "por", "rus", "jpn", "kor", "chi_sim"],
                ChoiceLabels: ["English", "German", "French", "Spanish", "Italian", "Portuguese", "Russian", "Japanese", "Korean", "Chinese (Simplified)"])]),
        new("image.exif.strip", "Strip all metadata (ExifTool)", Sections.Image, "optional",
            [".jpg", ".jpeg"], Capability.ExifTool, ActionKind.ExternalCli,
            Argv: ["-all=", "-o", "{out}", "{in}"], OutputExtension: "jpg", Subcategory: "Clean",
            AllowSameExtension: true),
        new("doc.pdftotext", "PDF to text (Poppler)", Sections.Document, "optional",
            [".pdf"], Capability.Poppler, ActionKind.ExternalCli,
            Argv: ["-layout", "-enc", "UTF-8", "{in}", "{out}"], OutputExtension: "txt", Subcategory: "Extract"),
        new("doc.pdf.images", "PDF to images (Poppler)", Sections.Document, "optional",
            [".pdf"], Capability.Poppler, ActionKind.ExternalCli,
            Argv: ["-png", "-r", "{opt.dpi:150}", "{in}", "{out}/page"], OutputIsFolder: true, Subcategory: "Convert",
            ExeName: "pdftoppm.exe",
            Params: [new("dpi", "Resolution", ParamKind.Choice, "150",
                Choices: ["150", "300"],
                ChoiceLabels: ["150 dpi (screen)", "300 dpi (print)"])]),
        new("doc.pdf.split", "Split PDF into pages (Poppler)", Sections.Document, "optional",
            [".pdf"], Capability.Poppler, ActionKind.ExternalCli,
            Argv: ["{in}", "{out}/page-%d.pdf"], OutputIsFolder: true, Subcategory: "Split",
            ExeName: "pdfseparate.exe"),
        new("doc.epub", "Convert to EPUB (Calibre)", Sections.Document, "optional",
            [".mobi", ".azw3", ".azw", ".docx", ".odt", ".html", ".htm", ".txt", ".fb2"],
            Capability.Calibre, ActionKind.ExternalCli,
            Argv: ["{in}", "{out}"], OutputExtension: "epub", Subcategory: "Convert"),
        new("doc.mobi", "Convert to MOBI (Calibre)", Sections.Document, "optional",
            [".epub", ".azw3", ".docx", ".odt", ".html", ".htm"],
            Capability.Calibre, ActionKind.ExternalCli,
            Argv: ["{in}", "{out}"], OutputExtension: "mobi", Subcategory: "Convert"),
        new("doc.pdf.compress", "Compress PDF (Ghostscript)", Sections.Document, "optional",
            [".pdf"], Capability.Ghostscript, ActionKind.ExternalCli,
            Argv: ["-sDEVICE=pdfwrite", "-dCompatibilityLevel=1.5", "-dPDFSETTINGS={opt.quality:/ebook}",
                   "-dNOPAUSE", "-dQUIET", "-dBATCH", "-sOutputFile={out}", "{in}"],
            OutputExtension: "pdf", Subcategory: "Optimize", AllowSameExtension: true,
            Params: [new("quality", "Quality", ParamKind.Choice, "/ebook",
                Choices: ["/screen", "/ebook", "/printer", "/prepress"],
                ChoiceLabels: ["Screen (smallest)", "eBook", "Print", "Prepress (largest)"])]),
    ];
}
