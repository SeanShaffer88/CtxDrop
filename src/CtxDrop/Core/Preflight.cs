using System.IO.Compression;
using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>
/// The checks that run before any action touches a file, and the proof applied to every output
/// before a run may call itself done. Both stop with a plain-English reason and leave the
/// originals exactly as they were: pre-flight runs before the handler, verification runs on the
/// temporary outputs before any of them is committed.
/// </summary>
public static class Preflight
{
    // These built-in actions do not reserve a result file; they must not write a directory probe.
    internal static bool HasNoOutput(DropAction action) => action.Id is
        "file.hash" or "file.checksum" or "checksum.verify" or "text.stats" or "file.peinfo";


    /// <summary>Null when the run may proceed; otherwise the reason it must not start.</summary>
    public static string? Check(DropAction action, IReadOnlyList<InputItem> items, Settings settings, Tools tools, OutputPlanner planner)
    {
        if (SubtitleConversionGate.IsBlocked(action)) return SubtitleConversionGate.Reason;
        if (items.Count == 0) return "No files to run on.";
        if (action.Id == SubtitleEmbedding.ActionId && SubtitleEmbedding.CheckSelection(items) is { } subtitleRefusal)
            return subtitleRefusal;

        foreach (var item in items)
        {
            if (action.MayTouchInputs && MutationPathPolicy.System.Check(item.Path) is { } blocked)
                return blocked;
            if (!File.Exists(item.Path)) return $"The file no longer exists: {Path.GetFileName(item.Path)}";
            if (item.CloudOnly) return $"{Path.GetFileName(item.Path)} is not on this computer. {Detector.NotOnThisComputer}";
            if (!item.Readable) return $"CtxDrop cannot read {Path.GetFileName(item.Path)} (locked or access denied).";
        }

        // The selection rule ("exactly two files") is a whole-set rule every caller must
        // honour; the per-file Accepts filter is the menu's business — a caller that hands
        // the runner a file outside it (a script, a test) gets the handler's own answer.
        var accepted = items.Where(action.Accepts).ToList();
        if (accepted.Count > 0 && action.Selection?.Invoke(accepted) is { } reason) return reason;
        if (accepted.Count == 0) accepted = items.ToList();

        foreach (var item in accepted)
        {
            if (action.NeedsFfmpeg(item) && tools.Ffmpeg is null)
                return "FFmpeg is not installed. Run 'CtxDrop.exe deps' for the guided install.";
            if (action.NeedsOffice && tools.Office is null)
                return "LibreOffice is not installed. Run 'CtxDrop.exe deps' for details.";
        }
        if (action.RequiredCapability is var cap && cap != Capability.None
            && (action.Descriptor?.ExeName is { } sibling
                ? ToolResolver.ResolveSibling(cap, settings, sibling)
                : ToolResolver.Resolve(cap, settings)) is null)
        {
            var dep = ToolCatalog.For(cap);
            return $"'{action.Title}' needs {dep?.DisplayName ?? cap.ToString()}, which is not on this computer. " +
                   (dep?.WingetId is { } w ? $"Install it with: winget install {w} — or run 'CtxDrop.exe deps' for all tools." : "Run 'CtxDrop.exe deps' for details.");
        }

        // Room for the output: outputs land beside the inputs (or in the configured output
        // folder), and a conversion needs roughly its input's size again. Refuse up front
        // rather than halfway through a batch.
        // Interactive ZIP plans perform their stricter existing-folder, hash and measured-space checks
        // before reserving anything. The generic probe can recreate a vanished directory.
        if (HasNoOutput(action) || action.Id == ZipSelection.ActionId) return null;
        try
        {
            var (dir, _) = planner.ResolveDir(accepted[0].Dir);
            var root = Path.GetPathRoot(Path.GetFullPath(dir));
            if (root is not null)
            {
                var free = new DriveInfo(root).AvailableFreeSpace;
                var needed = accepted.Sum(i => i.Size) + OutputPlanner.MinFreeBytes;
                if (free < needed)
                    return $"Not enough free space on {root}: this needs about {Fmt.Bytes(needed)}, only {Fmt.Bytes(free)} is free.";
            }
        }
        catch (ToolException ex)
        {
            // A known output refusal must settle the run before its handler starts.
            return ex.Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return $"CtxDrop cannot check the output folder: {ex.Message}";
        }
        return null;
    }
}

/// <summary>
/// Proves one finished output before it is committed: it exists, it is not empty, and — for the
/// formats with a cheap reliable check — it actually opens, decodes, or parses as what it claims
/// to be. Null means proven; anything else is the plain reason it was rejected.
/// </summary>
public static class OutputVerifier
{
    static readonly HashSet<string> MediaExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".mp4", ".m4a", ".m4b", ".m4v", ".mkv", ".mov", ".webm", ".wav", ".flac", ".ogg", ".oga",
        ".opus", ".aac", ".avi", ".mpg", ".mpeg", ".m2ts", ".mts", ".3gp",
    };

    public static async Task<string?> VerifyAsync(OutputTarget target, Tools tools, CancellationToken ct)
    {
        if (target.IsFolder)
            return Directory.Exists(target.TempPath) && Directory.EnumerateFileSystemEntries(target.TempPath).Any()
                ? null
                : "The output folder is missing or empty.";

        var fi = new FileInfo(target.TempPath);
        if (!fi.Exists) return "The output file is missing.";
        if (fi.Length == 0) return "The output file is empty.";

        var ext = Path.GetExtension(target.FinalPath);
        try
        {
            if (ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return VerifyPdf(target.TempPath, fi.Length);
            if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)) return VerifyZip(target.TempPath);
            if (ext.Equals(".json", StringComparison.OrdinalIgnoreCase)) return VerifyJson(target.TempPath, fi.Length);
            if (MediaExts.Contains(ext) && tools.Ffmpeg is { } ffmpeg)
                return await VerifyMediaAsync(ffmpeg, target.TempPath, fi.Length, ct).ConfigureAwait(false);
#if CTXDROP_PORTABLE
            if (PortableImages.ImageExtensions.Contains(ext))
                return await PortableImages.VerifyOutputAsync(target.TempPath, tools, ct).ConfigureAwait(false);
#else
            if (ImageOps.TryProbeSize(target.TempPath) is not null) return null;
#endif
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return $"The output is not correct: {ex.Message}";
        }
        return null;
    }

    static string? VerifyPdf(string path, long length)
    {
        Span<byte> head = stackalloc byte[5];
        using (var fs = File.OpenRead(path)) { if (fs.Read(head) < 5) return "The PDF is truncated."; }
        if (!head.SequenceEqual("%PDF-"u8)) return "The output is not a readable PDF (missing its header).";
        var tailLen = (int)Math.Min(2048, length);
        var tail = new byte[tailLen];
        using (var fs = File.OpenRead(path)) { fs.Seek(-tailLen, SeekOrigin.End); fs.ReadExactly(tail); }
        return System.Text.Encoding.ASCII.GetString(tail).Contains("%%EOF") ? null : "The PDF is truncated (no end marker).";
    }

    static string? VerifyZip(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return zip.Entries.Count > 0 ? null : "The archive is empty.";
    }

    static string? VerifyJson(string path, long length)
    {
        if (length > 64L * 1024 * 1024) return null; // too big to parse here; existence stands
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return null;
    }

    /// <summary>Media files up to this size get a full decode check. Larger files get the
    /// stream check only: a full decode of a very large file costs more time than the run
    /// itself is worth, and the header plus stream layout still has to read correctly.</summary>
    internal const long FullDecodeCapBytes = 256L * 1024 * 1024;

    /// <summary>ffmpeg must recognise a stream in the file — and, up to the size cap, decode
    /// every frame of it without an error. A damaged stream reports an error on decode even
    /// when its header reads fine, which is exactly the failure the stream check alone misses.</summary>
    static async Task<string?> VerifyMediaAsync(string ffmpeg, string path, long length, CancellationToken ct)
    {
        var sawStream = false;
        try
        {
            // FFmpeg's inspection form normally exits nonzero because no output was specified.
            // An observed stream is the evidence, but an interrupted probe is never evidence.
            var probe = await ProcessRunner.RunAsync(ffmpeg,
                ["-hide_banner", "-nostdin", "-protocol_whitelist", "file,pipe", "-i", path], null,
                line => { if (line.Contains("Stream #", StringComparison.Ordinal)) sawStream = true; },
                null, ct, limits: Ffmpeg.MetadataProbeLimits).ConfigureAwait(false);
            if (probe.Stalled) return "The media header check stopped before it finished.";
        }
        catch (ToolException ex) { return MediaCheckFailure(ex); }
        if (!sawStream) return "The output is not a readable media file (no stream found).";
        if (length > FullDecodeCapBytes) return null;

        var errors = new List<string>();
        ProcessResult result;
        try
        {
            result = await ProcessRunner.RunAsync(ffmpeg,
                ["-v", "error", "-nostdin", "-protocol_whitelist", "file,pipe", "-i", path, "-f", "null", "-"], null,
                line => { lock (errors) { if (errors.Count < 5) errors.Add(line); } },
                null, ct, limits: new(TimeSpan.FromSeconds(Math.Clamp(length / (1024 * 1024), 30, 600)),
                    2 * 1024 * 1024, 64 * 1024)).ConfigureAwait(false);
        }
        catch (ToolException ex) { return MediaCheckFailure(ex); }
        if (result.Stalled) return "The media decode check stopped before it finished.";
        return result.ExitCode != 0 || errors.Count > 0
            ? "The media stream is damaged or the decoder stopped early."
            : null;
    }

    static string MediaCheckFailure(ToolException ex) => ex.Message switch
    {
        "The external tool reached its time limit." => "The media check ran out of time, so the result was not proven.",
        "The external tool exceeded the output limit." or "The external tool exceeded the line length limit."
            => "The media check exceeded its output limit, so the result was not proven.",
        _ => "CtxDrop could not run the required media check, so the result was not proven.",
    };
}
