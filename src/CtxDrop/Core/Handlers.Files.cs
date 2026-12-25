using System.ComponentModel;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    // ── Files ────────────────────────────────────────────────────────────────────

    public static async Task Hash(JobContext c, CancellationToken ct)
    {
        long total = Math.Max(1, c.Items.Sum(i => i.Size)), done = 0;
        var buffer = new byte[1 << 20];
        var sb = new StringBuilder();
        string last = "";
        double reported = 0;
        for (int index = 0; index < c.Items.Count; index++)
        {
            var item = c.Items[index];
            c.ReportBatchProgress(index, item.Name);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var fs = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                1 << 16, FileOptions.SequentialScan | FileOptions.Asynchronous);
            int n;
            while ((n = await fs.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                sha.AppendData(buffer, 0, n);
                done += n;
                var p = (double)done / total;
                if (p - reported >= 0.01) { reported = p; c.Progress.Report(Math.Min(p, 0.99)); }
            }
            last = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            sb.AppendLine(c.Items.Count == 1 ? last : $"{last}  {item.RelativePath}");
            c.ReportBatchProgress(index + 1, item.Name);
        }
        c.ClipboardText = sb.ToString().TrimEnd();
        c.Message = c.Items.Count == 1 ? $"SHA-256 {last}" : $"{c.Items.Count} hashes";
    }

    /// <summary>
    /// Checks the files a .sha256/.sha512/.md5 file names against their recorded hashes.
    /// Produces no outputs: a clean run ends Done with the per-file report (also copied);
    /// any bad or missing file fails the run with the same report as the reason.
    /// </summary>
    public static async Task VerifyChecksum(JobContext c, CancellationToken ct)
    {
        var algo = ChecksumFile.AlgorithmForExtension(c.Item.Ext)
            ?? throw new ToolException($"'{c.Item.Name}' is not a checksum file CtxDrop can read.");
        var entries = ChecksumFile.Parse(
            await File.ReadAllTextAsync(c.Item.Path, ct).ConfigureAwait(false), algo);
        if (entries.Count == 0)
            throw new ToolException($"No {algo.ToUpperInvariant()} checksums found in '{c.Item.Name}'.");
        var lines = new List<ChecksumLine>();
        for (int i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var target = ChecksumFile.TargetPath(entry, c.Item.Path);
            string? actual = File.Exists(target)
                ? await FileTools.HashFileAsync(target, algo, null, ct).ConfigureAwait(false)
                : null;
            lines.Add(ChecksumFile.Judge(ChecksumFile.DisplayName(entry, c.Item.Path), entry.Hash, actual));
            c.Progress.Report((double)(i + 1) / entries.Count);
        }
        var report = ChecksumFile.Report(lines);
        if (!ChecksumFile.AllOk(lines)) throw new ToolException(report);
        c.Message = report;
        c.ClipboardText = report;
    }

    /// Renames the file itself: find and replace in the stem, the extension untouched.
    /// The new name goes through the planner (a taken name gets the _2 treatment), the
    /// file moves to the reserved temp name, and the normal verify → commit step lands
    /// it on the new name. The action may touch its input, so the runner has already
    /// copied the original into the run's backup batch: undo puts the old name back.
    /// </summary>
    public static Task Rename(JobContext c, CancellationToken ct)
    {
        var r = FileRename.Transform(c.Item.Stem, c.Str("find"), c.Str("replace"));
        if (!r.Ok) { c.Skip(r.SkipReason!); return Task.CompletedTask; }
        var o = c.NewOutputIn(c.Item.Dir, r.NewStem!, c.Item.Ext);
        ct.ThrowIfCancellationRequested();
        MutationPathPolicy.System.Demand(c.Item.Path);
        MutationPathPolicy.System.Demand(o.TempPath);
        File.Move(c.Item.Path, o.TempPath);
        c.Message = $"{c.Item.Name} → {Path.GetFileName(o.FinalPath)}";
        return Task.CompletedTask;
    }

    static readonly HashSet<string> Precompressed = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".gz", ".xz", ".bz2", ".mp4", ".mkv", ".mov", ".webm", ".avi", ".mp3", ".m4a",
        ".ogg", ".opus", ".flac", ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".avif", ".docx", ".xlsx", ".pptx",
    };

    /// <summary>Name for one output covering a batch: the file's stem, the dropped folder's name, or the parent folder's.</summary>
    public static string BatchStem(JobContext c)
    {
        var first = c.Item;
        if (c.Items.Count == 1) return first.Stem;
        var tops = c.Items.Select(i => i.RelativePath.Split(Path.DirectorySeparatorChar)[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool oneFolder = tops.Count == 1 && c.Items.All(i => i.RelativePath.Contains(Path.DirectorySeparatorChar));
        return oneFolder ? tops[0] : (Path.GetFileName(first.BaseDir.TrimEnd(Path.DirectorySeparatorChar)) is { Length: > 0 } d ? d : "Archive");
    }

    public static async Task Zip(JobContext c, CancellationToken ct)
    {
        var first = c.Item;
        var o = c.NewOutputIn(first.BaseDir, BatchStem(c), ".zip");
        long total = Math.Max(1, c.Items.Sum(i => i.Size)), done = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skipped = new List<string>();
        int added = 0;
        await using (var fs = new FileStream(o.TempPath, FileMode.CreateNew, FileAccess.Write))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            for (int index = 0; index < c.Items.Count; index++)
            {
                var item = c.Items[index];
                c.ReportBatchProgress(index, item.Name);
                ct.ThrowIfCancellationRequested();
                await using var src = OpenForArchive(item, skipped);
                if (src is null) { done += item.Size; c.ReportBatchProgress(index + 1, item.Name); continue; }
                var name = item.RelativePath.Replace('\\', '/');
                for (int n = 2; !names.Add(name); n++)
                    name = $"{Path.GetFileNameWithoutExtension(item.RelativePath)} ({n}){item.Ext}";
                var level = Precompressed.Contains(item.Ext) ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                var entry = zip.CreateEntry(name, level);
                entry.LastWriteTime = ZipTime(File.GetLastWriteTime(item.Path));
                await using (var dst = entry.Open())
                    await CopyAsync(src, dst, n => { done += n; c.Progress.Report(Math.Min(0.99, (double)done / total)); }, ct).ConfigureAwait(false);
                added++;
                c.ReportBatchProgress(index + 1, item.Name);
            }
        }
        c.Message = ArchiveMessage(added, new FileInfo(o.TempPath).Length, skipped);
    }

    /// <summary>
    /// Builds one .cbz from the dropped images, in drop order. The entries are named
    /// page-001, page-002… so every reader shows the pages in the order the user
    /// dropped. Page formats are already compressed, so they are stored as they are.
    /// </summary>
    public static async Task BuildComic(JobContext c, CancellationToken ct)
    {
        var first = c.Item;
        var o = c.NewOutputIn(first.BaseDir, BatchStem(c), ".cbz");
        long total = Math.Max(1, c.Items.Sum(i => i.Size)), done = 0;
        var skipped = new List<string>();
        int added = 0;
        await using (var fs = new FileStream(o.TempPath, FileMode.CreateNew, FileAccess.Write))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            for (int index = 0; index < c.Items.Count; index++)
            {
                var item = c.Items[index];
                c.ReportBatchProgress(index, item.Name);
                ct.ThrowIfCancellationRequested();
                await using var src = OpenForArchive(item, skipped);
                if (src is null) { done += item.Size; c.ReportBatchProgress(index + 1, item.Name); continue; }
                var level = Precompressed.Contains(item.Ext) ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                var entry = zip.CreateEntry($"page-{added + 1:D3}{item.Ext}", level);
                entry.LastWriteTime = ZipTime(File.GetLastWriteTime(item.Path));
                await using (var dst = entry.Open())
                    await CopyAsync(src, dst, n => { done += n; c.Progress.Report(Math.Min(0.99, (double)done / total)); }, ct).ConfigureAwait(false);
                added++;
                c.ReportBatchProgress(index + 1, item.Name);
            }
        }
        c.Message = ArchiveMessage(added, new FileInfo(o.TempPath).Length, skipped);
    }

    /// <summary>
    /// Opens a file to archive, sharing it with programs that have it open (a log being written still reads).
    /// A file that can't be opened (locked, access denied, gone) is listed in <paramref name="skipped"/> and the
    /// archive goes on without it.
    /// </summary>
    internal static FileStream? OpenForArchive(InputItem item, List<string> skipped)
    {
        try
        {
            return new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Info($"Archive: skipped {item.Path}: {ex.Message}");
            skipped.Add(item.RelativePath);
            return null;
        }
    }

    /// <summary>"12 files → 3.4 MB", plus which files were left out. Fails when none could be read.</summary>
    internal static string ArchiveMessage(int added, long size, IReadOnlyList<string> skipped)
    {
        string Names() => string.Join(", ", skipped.Take(3)) + (skipped.Count > 3 ? $" and {skipped.Count - 3} more" : "");
        if (added == 0)
            throw new ToolException($"CtxDrop cannot read any of the files (another program uses them, or access is denied): {Names()}");
        var msg = $"{Fmt.Plural(added, "file")} → {Fmt.Bytes(size)}";
        return skipped.Count == 0 ? msg : $"{msg} · {skipped.Count} left out (in use or access denied): {Names()}";
    }

    /// <summary>Copies in 1 MB steps so a large file reports progress and stops promptly on cancel.</summary>
    internal static async Task CopyAsync(Stream src, Stream dst, Action<int> copied, CancellationToken ct)
    {
        var buffer = new byte[1 << 20];
        int n;
        while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            copied(n);
        }
    }

    /// <summary>Zip dates run from 1980 to 2107.</summary>
    static DateTimeOffset ZipTime(DateTime t) =>
        t.Year < 1980 ? new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero) : t.Year > 2107 ? new DateTimeOffset(2107, 12, 31, 0, 0, 0, TimeSpan.Zero) : t;

    public static async Task ExtractZip(JobContext c, CancellationToken ct)
    {
        var o = c.NewFolder("");
        var dest = Path.GetFullPath(o.TempPath) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(c.Item.Path);

        // Reserve space from declared sizes. Check each decoded payload before publication.
        long needed = zip.Entries.Sum(e => e.Length);
        if (needed > OutputPlanner.ExtractBudget(dest)) throw OutputPlanner.NoRoomToExtract(dest);

        byte[] buffer = new byte[LegacyZipPayload.BufferSize];
        int i = 0;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var full = Path.GetFullPath(Path.Combine(dest, entry.FullName));
            if (!full.StartsWith(dest, StringComparison.OrdinalIgnoreCase))
                throw new ToolException("CtxDrop did not extract an unsafe path in the archive.");
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                if (entry.Length != 0 || entry.Crc32 != 0) throw LegacyZipPayload.IntegrityFailure();
                Directory.CreateDirectory(full);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                await ExtractZipMember(c, entry, full, buffer, i, zip.Entries.Count, ct).ConfigureAwait(false);
            }
            c.Progress.Report(Math.Min(0.99, (double)++i / Math.Max(1, zip.Entries.Count)));
        }
    }

    /// <summary>
    /// Pulls the page images out of a .cbz into a new folder, in reading order. Entries
    /// that are not pages (notes, ComicInfo.xml, system junk) stay in the archive, and
    /// the message counts them. Page names are flattened to bare file names, so an
    /// entry path can never escape the output folder.
    /// </summary>
    public static async Task ExtractComic(JobContext c, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(c.Item.Path);
        var byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in zip.Entries) byName.TryAdd(e.FullName, e);
        var (pages, skipped) = ComicArchive.Plan(byName.Keys);
        if (pages.Count == 0) { c.Skip("No page images in this comic file."); return; }

        var o = c.NewFolder("_pages");
        var dest = Path.GetFullPath(o.TempPath) + Path.DirectorySeparatorChar;
        // Reserve space from declared sizes. Check each decoded payload before publication.
        long needed = pages.Sum(p => byName[p].Length);
        if (needed > OutputPlanner.ExtractBudget(dest)) throw OutputPlanner.NoRoomToExtract(dest);

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        byte[] buffer = new byte[LegacyZipPayload.BufferSize];
        for (int i = 0; i < pages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var raw = ComicArchive.FileName(pages[i]);
            var name = OutputPlanner.SafeStem(Path.GetFileNameWithoutExtension(raw)) + Path.GetExtension(raw);
            if (!used.Add(name))
            {
                var stem = Path.GetFileNameWithoutExtension(name);
                var ext = Path.GetExtension(name);
                for (int n = 2; ; n++)
                {
                    var candidate = $"{stem} ({n}){ext}";
                    if (used.Add(candidate)) { name = candidate; break; }
                }
            }
            await ExtractZipMember(c, byName[pages[i]], Path.Combine(dest, name), buffer, i, pages.Count, ct).ConfigureAwait(false);
            c.Progress.Report(Math.Min(0.99, (double)(i + 1) / pages.Count));
        }
        c.Message = skipped == 0
            ? $"{Fmt.Plural(pages.Count, "page")} extracted"
            : $"{Fmt.Plural(pages.Count, "page")} extracted · {skipped} left out (not images)";
    }

    static Task ExtractZipMember(JobContext c, ZipArchiveEntry entry, string path, byte[] buffer,
        int completed, int total, CancellationToken ct)
    {
        // Throttle real byte progress within each member; keep the existing
        // completion report at the end of each member.
        double reported = (double)completed / total;
        return LegacyZipPayload.ExtractAsync(entry, path, buffer, bytes =>
        {
            double value = Math.Min(0.99, (completed + (double)bytes / entry.Length) / total);
            if (value - reported >= 0.01)
            {
                reported = value;
                c.Progress.Report(value);
            }
        }, ct);
    }
}
