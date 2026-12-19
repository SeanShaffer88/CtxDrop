using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace CtxDrop.Core;

/// <summary>Pure helpers for file reports, checksums and PE headers (testable without the UI).</summary>
public static class FileTools
{
    public static readonly string[] HashAlgorithms = ["sha256", "sha1", "md5", "sha512", "crc32"];

    public static async Task<string> HashFileAsync(string path, string algo, IProgress<long>? read, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            65536, FileOptions.SequentialScan | FileOptions.Asynchronous);
        return (await HashStreamAsync(stream, [algo], read, ct).ConfigureAwait(false))[algo];
    }

    /// <summary>Computes selected checksums in one bounded streaming pass. Caller owns the opened stream and identity checks.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> HashStreamAsync(Stream stream, IReadOnlyList<string> algorithms,
        IProgress<long>? read, CancellationToken ct, long? maximumBytes = null)
    {
        if (algorithms.Count == 0 || algorithms.Any(algo => !HashAlgorithms.Contains(algo))) throw new ArgumentException("Choose a supported checksum algorithm.");
        var hashes = new Dictionary<string, IncrementalHash>(StringComparer.Ordinal);
        Crc32? crc = algorithms.Contains("crc32") ? new Crc32() : null;
        try
        {
            foreach (string algo in algorithms.Distinct().Where(algo => algo != "crc32"))
                hashes.Add(algo, IncrementalHash.CreateHash(algo switch
                { "sha256" => HashAlgorithmName.SHA256, "sha512" => HashAlgorithmName.SHA512, "sha1" => HashAlgorithmName.SHA1, "md5" => HashAlgorithmName.MD5, _ => throw new ArgumentException("Unknown checksum.") }));
            var buffer = new byte[1 << 20]; int length; long total = 0;
            while ((length = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                if (maximumBytes is { } limit && length > limit - total) throw new IOException("The source exceeds its captured length.");
                total += length;
                foreach (var hash in hashes.Values) hash.AppendData(buffer, 0, length);
                crc?.Append(buffer.AsSpan(0, length)); read?.Report(length);
            }
            var result = hashes.ToDictionary(pair => pair.Key, pair => Convert.ToHexStringLower(pair.Value.GetHashAndReset()), StringComparer.Ordinal);
            if (crc is not null) result.Add("crc32", crc.Value.ToString("x8", CultureInfo.InvariantCulture));
            return result;
        }
        finally { foreach (var hash in hashes.Values) hash.Dispose(); }
    }
    /// <summary>Bytes read from the start of each same-size file before deciding whether to read it all.</summary>
    public const int PrefixBytes = 64 * 1024;

    /// <summary>
    /// Sets of identical files (two or more each). Only files of the same size can match; of those, only ones whose
    /// first 64 KB match are read in full, so a folder of same-size photos costs 64 KB per photo, not every byte.
    /// Files no larger than 64 KB are settled by that first read alone. <paramref name="onFullRead"/> is for tests.
    /// </summary>
    public static async Task<List<List<T>>> DuplicateGroupsAsync<T>(IReadOnlyList<T> files, Func<T, string> path, Func<T, long> size,
        IProgress<double>? progress, CancellationToken ct, Action<T>? onFullRead = null, Action<int, int, string?>? onItemProgress = null)
    {
        var sameSize = files.Where(f => size(f) > 0).GroupBy(size).Where(g => g.Count() > 1).ToList();
        var bySize = sameSize.SelectMany(g => g).ToList();
        int prefixDone = 0;
        var byPrefix = new List<List<T>>();
        foreach (var g in sameSize)
        {
            var sets = new Dictionary<string, List<T>>();
            foreach (var f in g)
            {
                var h = await HashPrefixAsync(path(f), PrefixBytes, ct).ConfigureAwait(false);
                if (!sets.TryGetValue(h, out var list)) sets[h] = list = [];
                list.Add(f);
                prefixDone++;
                progress?.Report(0.2 * prefixDone / Math.Max(1, bySize.Count));
                onItemProgress?.Invoke(prefixDone, files.Count, Path.GetFileName(path(f)));
            }
            byPrefix.AddRange(sets.Values.Where(l => l.Count > 1));
        }

        var result = new List<List<T>>();
        var needFull = byPrefix.Where(l => size(l[0]) > PrefixBytes).ToList();
        result.AddRange(byPrefix.Where(l => size(l[0]) <= PrefixBytes));
        long total = Math.Max(1, needFull.Sum(l => l.Sum(size))), done = 0;
        foreach (var l in needFull)
        {
            var sets = new Dictionary<string, List<T>>();
            foreach (var f in l)
            {
                onFullRead?.Invoke(f);
                onItemProgress?.Invoke(prefixDone, files.Count, Path.GetFileName(path(f)));
                var h = await HashFileAsync(path(f), "sha256", null, ct).ConfigureAwait(false);
                if (!sets.TryGetValue(h, out var list)) sets[h] = list = [];
                list.Add(f);
                done += size(f);
                progress?.Report(Math.Min(0.99, 0.2 + 0.8 * done / total));
            }
            result.AddRange(sets.Values.Where(s => s.Count > 1));
        }
        return result;
    }

    static async Task<string> HashPrefixAsync(string path, int bytes, CancellationToken ct)
    {
        var buffer = new byte[bytes];
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.Asynchronous);
        int n = await fs.ReadAtLeastAsync(buffer, bytes, throwOnEndOfStream: false, ct).ConfigureAwait(false);
        return Convert.ToHexString(SHA256.HashData(buffer.AsSpan(0, n)));
    }

    public static string AlgoLabel(string algo) => algo switch
    {
        "sha1" => "SHA-1", "md5" => "MD5", "sha512" => "SHA-512", "crc32" => "CRC-32", _ => "SHA-256",
    };

    /// <summary>Size report: totals, per-extension breakdown and the largest files.</summary>
    public static string Report(IReadOnlyList<(string RelativePath, long Size)> files, string title)
    {
        var sb = new StringBuilder();
        long total = files.Sum(f => f.Size);
        sb.AppendLine(title);
        sb.AppendLine($"{files.Count} files, {Fmt.Bytes(total)} ({total:N0} bytes)".Replace(' ', ' '));
        sb.AppendLine();
        sb.AppendLine("By type");
        foreach (var g in files.GroupBy(f => Path.GetExtension(f.RelativePath).ToLowerInvariant() is { Length: > 0 } e ? e : "(none)")
                     .Select(g => (Ext: g.Key, Count: g.Count(), Size: g.Sum(f => f.Size)))
                     .OrderByDescending(g => g.Size).ThenBy(g => g.Ext, StringComparer.Ordinal))
        {
            double pct = total == 0 ? 0 : 100.0 * g.Size / total;
            sb.AppendLine(CultureInfo.InvariantCulture, $"  {g.Ext,-12} {g.Count,7} files  {Fmt.Bytes(g.Size),10}  {pct,5:0.0}%");
        }
        sb.AppendLine();
        sb.AppendLine("Largest files");
        foreach (var f in files.OrderByDescending(f => f.Size).ThenBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase).Take(25))
            sb.AppendLine(CultureInfo.InvariantCulture, $"  {Fmt.Bytes(f.Size),10}  {f.RelativePath}");
        var folders = files.Where(f => f.RelativePath.Contains(Path.DirectorySeparatorChar))
            .GroupBy(f => f.RelativePath[..f.RelativePath.IndexOf(Path.DirectorySeparatorChar)], StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key, Size: g.Sum(f => f.Size), Count: g.Count())).OrderByDescending(g => g.Size).ToList();
        if (folders.Count > 1)
        {
            sb.AppendLine();
            sb.AppendLine("Top-level folders");
            foreach (var d in folders.Take(25))
                sb.AppendLine(CultureInfo.InvariantCulture, $"  {Fmt.Bytes(d.Size),10}  {d.Name}{Path.DirectorySeparatorChar}  ({d.Count} files)");
        }
        return sb.ToString();
    }

    public sealed record PeInfo(string Machine, bool Is64, bool IsDll, string Subsystem, DateTimeOffset? Built,
        bool DotNet, bool HasSignature, bool Aslr, bool Dep, bool Cfg, bool HighEntropy, int Sections);

    /// <summary>Reads a PE (exe/dll/sys) header. Null when the file isn't a valid PE image.</summary>
    public static PeInfo? ReadPe(ReadOnlySpan<byte> h)
    {
        if (h.Length < 0x40 || h[0] != 'M' || h[1] != 'Z') return null;
        int pe = BitConverter.ToInt32(h[0x3C..]);
        if (pe < 0x40 || pe > h.Length - 24 || h[pe] != 'P' || h[pe + 1] != 'E' || h[pe + 2] != 0 || h[pe + 3] != 0) return null;
        int coff = pe + 4;
        ushort machine = BitConverter.ToUInt16(h[coff..]);
        ushort sections = BitConverter.ToUInt16(h[(coff + 2)..]);
        uint stamp = BitConverter.ToUInt32(h[(coff + 4)..]);
        ushort optSize = BitConverter.ToUInt16(h[(coff + 16)..]);
        ushort chars = BitConverter.ToUInt16(h[(coff + 18)..]);
        int opt = coff + 20;
        if (optSize < 70 || opt + optSize > h.Length) return null;
        ushort magic = BitConverter.ToUInt16(h[opt..]);
        bool is64 = magic == 0x20B;
        if (magic != 0x10B && !is64) return null;
        ushort subsystem = BitConverter.ToUInt16(h[(opt + 68)..]);
        ushort dllChars = BitConverter.ToUInt16(h[(opt + 70)..]);
        int dirs = opt + (is64 ? 112 : 96);
        int count = (int)BitConverter.ToUInt32(h[(dirs - 4)..]);
        uint clr = count > 14 && dirs + 15 * 8 <= opt + optSize ? BitConverter.ToUInt32(h[(dirs + 14 * 8 + 4)..]) : 0;
        uint security = count > 4 && dirs + 5 * 8 <= opt + optSize ? BitConverter.ToUInt32(h[(dirs + 4 * 8 + 4)..]) : 0;
        return new PeInfo(
            machine switch { 0x14C => "x86", 0x8664 => "x64", 0xAA64 => "ARM64", 0x1C4 => "ARM", 0x200 => "IA-64", _ => $"0x{machine:X4}" },
            is64, (chars & 0x2000) != 0,
            subsystem switch { 1 => "Native", 2 => "Windows GUI", 3 => "Console", 9 => "Windows CE", 10 or 11 or 12 => "EFI", _ => $"{subsystem}" },
            // Reproducible builds store a hash here, not a time: only show plausible dates.
            stamp is > 631152000 and < 2524608000 ? DateTimeOffset.FromUnixTimeSeconds(stamp) : null,
            clr > 0, security > 0,
            (dllChars & 0x40) != 0, (dllChars & 0x100) != 0, (dllChars & 0x4000) != 0, (dllChars & 0x20) != 0, sections);
    }

    public static string DescribePe(PeInfo p, FileVersionInfo? v, string name)
    {
        var sb = new StringBuilder();
        sb.AppendLine(name);
        void Row(string k, string? val) { if (!string.IsNullOrWhiteSpace(val)) sb.AppendLine($"  {k,-16} {val.Trim()}"); }
        Row("Type", (p.IsDll ? "DLL" : "Program") + $", {p.Machine}, {p.Subsystem}" + (p.DotNet ? ", .NET" : ""));
        Row("Product", v?.ProductName);
        Row("Company", v?.CompanyName);
        Row("Description", v?.FileDescription);
        Row("File version", v?.FileVersion);
        Row("Product version", v?.ProductVersion);
        Row("Built", p.Built?.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture));
        Row("Signature", p.HasSignature ? "present (not verified)" : "none");
        Row("Hardening", string.Join(", ", new[] { p.Aslr ? "ASLR" : null, p.HighEntropy ? "high-entropy ASLR" : null, p.Dep ? "DEP" : null, p.Cfg ? "CFG" : null }.Where(x => x != null)) is { Length: > 0 } hard ? hard : "none");
        return sb.ToString();
    }
}

/// <summary>Handlers for the text, checksum, report, archive and PE actions.</summary>
internal static class ToolHandlers
{
    static readonly UTF8Encoding Utf8NoBom = new(false);

    static Encoding SameEncoding(string enc) => enc switch
    {
        "UTF-8 with BOM" => new UTF8Encoding(true),
        "UTF-16 LE" => new UnicodeEncoding(false, true),
        "UTF-16 BE" => new UnicodeEncoding(true, true),
        _ => Utf8NoBom,
    };

    static async Task Transform(JobContext c, CancellationToken ct, string suffix, Func<string, string> f)
    {
        var (text, enc) = TextOps.Decode(await TextOps.ReadFileAsync(c.Item.Path, ct).ConfigureAwait(false));
        var result = f(text);
        if (result == text) { c.Skip("Nothing to change"); return; }
        await File.WriteAllTextAsync(c.NewSuffixed(suffix, c.Item.Ext).TempPath, result, SameEncoding(enc), ct).ConfigureAwait(false);
    }

    public static async Task Lines(JobContext c, CancellationToken ct)
    {
        var op = c.Str("lines") is { Length: > 0 } s ? s : "sort";
        if (TextStream.IsLarge(c.Item.Path))
        {
            var o = c.NewSuffixed("_" + op, c.Item.Ext);
            await TextStream.TransformLinesAsync(c.Item.Path, o.TempPath, op, ct).ConfigureAwait(false);
            if (await TextStream.FilesEqualAsync(c.Item.Path, o.TempPath, ct).ConfigureAwait(false))
            {
                c.Drop(o);
                c.Skip("Nothing to change");
            }
            return;
        }
        await Transform(c, ct, "_" + op, t => TextTools.Lines(t, op)).ConfigureAwait(false);
    }

    public static Task FilterLines(JobContext c, CancellationToken ct) =>
        Handlers.FilterTextLines(c,ct,c.Str("find"),c.Str("filtermode")!="remove",!c.Bool("matchcase"),c.Str("match")=="regex","_filtered");

    public static Task Case(JobContext c, CancellationToken ct)
    {
        var op = c.Str("case") is { Length: > 0 } s ? s : "lower";
        return Transform(c, ct, "_" + op, t => TextTools.Case(t, op));
    }

    public static async Task Extract(JobContext c, CancellationToken ct)
    {
        var what = c.Str("extract") is { Length: > 0 } s ? s : "emails";
        var found = TextTools.Extract(TextOps.Decode(await TextOps.ReadFileAsync(c.Item.Path, ct).ConfigureAwait(false)).Text, what);
        if (found.Count == 0) { c.Skip("None found"); return; }
        var o = c.NewSuffixed("_" + what, ".txt");
        await File.WriteAllTextAsync(o.TempPath, string.Join(Environment.NewLine, found) + Environment.NewLine, Utf8NoBom, ct).ConfigureAwait(false);
        c.Message = $"{found.Count} found";
    }

    public static async Task StripHtml(JobContext c, CancellationToken ct)
    {
        var text = TextTools.StripHtml(TextOps.Decode(await TextOps.ReadFileAsync(c.Item.Path, ct).ConfigureAwait(false)).Text);
        await File.WriteAllTextAsync(c.NewOutput(".txt", "_text").TempPath, text, Utf8NoBom, ct).ConfigureAwait(false);
    }

    public static async Task Stats(JobContext c, CancellationToken ct)
    {
        var s = TextStream.IsLarge(c.Item.Path)
            ? await TextStream.CountAsync(c.Item.Path, ct).ConfigureAwait(false)
            : TextTools.Count(TextOps.Decode(await TextOps.ReadFileAsync(c.Item.Path, ct).ConfigureAwait(false)).Text);
        var inv = CultureInfo.InvariantCulture;
        c.ClipboardText = string.Format(inv, "{0}: {1:N0} lines, {2:N0} words, {3:N0} characters ({4:N0} without spaces)",
            c.Item.Name, s.Lines, s.Words, s.Chars, s.CharsNoSpaces);
        if (c.Item.Size <= TextUtilities.MaxInputChars)
            c.ClipboardText += "\n" + TextUtilities.ReadingReport(TextOps.Decode(await TextOps.ReadFileAsync(c.Item.Path, ct).ConfigureAwait(false)).Text, ct);
        else
            c.ClipboardText += string.Format(inv, "\nReading time: {0} min at 200 words/minute. Top words are available for files up to 4 MB.", (int)Math.Ceiling(s.Words / 200.0));
        c.Message = string.Format(inv, "{0:N0} words · {1:N0} lines", s.Words, s.Lines);
    }

    public static async Task Codec(JobContext c, CancellationToken ct)
    {
        var op = c.Str("codec") is { Length: > 0 } s ? s : "base64";
        byte[] result;
        try { result = TextTools.Codec(await TextOps.ReadFileAsync(c.Item.Path, ct).ConfigureAwait(false), op); }
        catch (FormatException) { throw new ToolException(op.StartsWith("hex", StringComparison.Ordinal) ? "This is not valid hex text." : "This is not valid Base64 text."); }
        bool decode = op.EndsWith("-decode", StringComparison.Ordinal);
        string ext = !decode ? ".txt" : TextTools.LooksLikeText(result) ? ".txt" : ".bin";
        string suffix = "_" + op.Replace("-decode", "-decoded", StringComparison.Ordinal);
        await File.WriteAllBytesAsync(c.NewSuffixed(suffix, ext).TempPath, result, ct).ConfigureAwait(false);
    }

    // ── Checksums and reports ──────────────────────────────────────────────────

    static IProgress<long> ByteProgress(JobContext c)
    {
        long total = Math.Max(1, c.Items.Sum(i => i.Size)), done = 0;
        double reported = 0;
        return new SyncProgress<long>(n =>
        {
            done += n;
            var p = (double)done / total;
            if (p - reported >= 0.01) { reported = p; c.Progress.Report(Math.Min(p, 0.99)); }
        });
    }

    public static async Task Checksum(JobContext c, CancellationToken ct)
    {
        var algo = c.Str("algo") is { Length: > 0 } s ? s : "sha256";
        var progress = ByteProgress(c);
        var sb = new StringBuilder();
        string last = "";
        for (int i = 0; i < c.Items.Count; i++)
        {
            var item = c.Items[i];
            c.ReportBatchProgress(i, item.Name);
            last = await FileTools.HashFileAsync(item.Path, algo, progress, ct).ConfigureAwait(false);
            sb.AppendLine(c.Items.Count == 1 ? last : $"{last}  {item.RelativePath}");
            c.ReportBatchProgress(i + 1, item.Name);
        }
        c.ClipboardText = sb.ToString().TrimEnd();
        c.Message = c.Items.Count == 1 ? $"{FileTools.AlgoLabel(algo)} {last}" : $"{c.Items.Count} hashes";
    }

    /// <summary>A sha256sum-compatible checksum file beside the files ("hash *path", forward slashes).</summary>
    public static async Task Manifest(JobContext c, CancellationToken ct)
    {
        var progress = ByteProgress(c);
        var sb = new StringBuilder();
        var ordered = c.Items.OrderBy(i => i.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            var item = ordered[i];
            c.ReportBatchProgress(i, item.Name);
            var hash = await FileTools.HashFileAsync(item.Path, "sha256", progress, ct).ConfigureAwait(false);
            sb.Append(hash).Append(" *").Append(item.RelativePath.Replace('\\', '/')).Append('\n');
            c.ReportBatchProgress(i + 1, item.Name);
        }
        var o = c.NewOutputIn(c.Item.BaseDir, Handlers.BatchStem(c), ".sha256");
        await File.WriteAllTextAsync(o.TempPath, sb.ToString(), Utf8NoBom, ct).ConfigureAwait(false);
        c.Message = Fmt.Plural(c.Items.Count, "file");
    }

    public static async Task Report(JobContext c, CancellationToken ct)
    {
        c.ReportBatchProgress(0, c.Item.Name);
        var stem = Handlers.BatchStem(c);
        var text = FileTools.Report(c.Items.Select(i => (i.RelativePath, i.Size)).ToList(), $"Size report: {stem}");
        var o = c.NewOutputIn(c.Item.BaseDir, stem + " size report", ".txt");
        await File.WriteAllTextAsync(o.TempPath, text, Utf8NoBom, ct).ConfigureAwait(false);
        c.Message = $"{Fmt.Plural(c.Items.Count, "file")}, {Fmt.Bytes(c.Items.Sum(i => i.Size))}";
        c.ReportBatchProgress(c.Items.Count, c.Item.Name);
    }

    public static async Task Duplicates(JobContext c, CancellationToken ct)
    {
        var groups = (await FileTools.DuplicateGroupsAsync(c.Items, i => i.Path, i => i.Size, c.Progress, ct,
                onItemProgress: (done, _, current) => c.ReportBatchProgress(done, current)).ConfigureAwait(false))
            .OrderByDescending(l => l[0].Size * (l.Count - 1)).ToList();
        c.ReportBatchProgress(c.Items.Count);
        if (groups.Count == 0) { c.Skip("No duplicates"); return; }
        long wasted = groups.Sum(g => g[0].Size * (g.Count - 1));
        var sb = new StringBuilder();
        sb.AppendLine($"{groups.Count} sets of identical files; {Fmt.Bytes(wasted)} could be freed.");
        foreach (var g in groups)
        {
            sb.AppendLine();
            sb.AppendLine($"{Fmt.Bytes(g[0].Size)} × {g.Count}");
            foreach (var i in g.OrderBy(i => i.RelativePath, StringComparer.OrdinalIgnoreCase)) sb.AppendLine("  " + i.RelativePath);
        }
        var o = c.NewOutputIn(c.Item.BaseDir, Handlers.BatchStem(c) + " duplicates", ".txt");
        await File.WriteAllTextAsync(o.TempPath, sb.ToString(), Utf8NoBom, ct).ConfigureAwait(false);
        c.Message = $"{groups.Count} sets · {Fmt.Bytes(wasted)}";
    }

    // ── Archives ───────────────────────────────────────────────────────────────

    public static async Task TarGz(JobContext c, CancellationToken ct)
    {
        var o = c.NewOutputIn(c.Item.BaseDir, Handlers.BatchStem(c), ".tar.gz");
        (int added, List<string> skipped) archive;
        await using (var fs = new FileStream(o.TempPath, FileMode.CreateNew, FileAccess.Write))
        await using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
            archive = await WriteTar(c, gz, maxBytes: null, ct).ConfigureAwait(false);
        c.Message = Handlers.ArchiveMessage(archive.added, new FileInfo(o.TempPath).Length, archive.skipped);
    }

    internal static async Task TarWithSevenZip(JobContext c, string format, CancellationToken ct)
    {
        const long maxBytes = 2L * 1024 * 1024 * 1024;
        if (format is not ("bzip2" or "xz")) throw new ArgumentOutOfRangeException(nameof(format));
        if (c.Items.Sum(i => i.Size) > maxBytes) throw new ToolException("Select at most 2 GiB of files.");
        string extension = format == "bzip2" ? ".tar.bz2" : ".tar.xz";
        string exe = ToolResolver.Resolve(Capability.SevenZip, c.Settings) ?? throw new ToolException("Install or configure 7-Zip for this archive format.");
        var output = c.NewOutputIn(c.Item.BaseDir, Handlers.BatchStem(c), extension);
        string work = Path.Combine(AppPaths.TempDir, "pack-tar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string stage = Path.Combine(work, "payload.tar");
            (int added, List<string> skipped) archive;
            await using (var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                archive = await WriteTar(c, file, maxBytes, ct).ConfigureAwait(false);
            if (archive.added == 0 || archive.skipped.Count != 0)
                throw new ToolException("One or more inputs could not be read. No archive was saved.");
            var result = await ProcessRunner.RunAsync(exe, ["a", "-t" + format, "-bd", "-mmt=2", "-mx=3", "--", output.TempPath, stage],
                null, null, null, ct, work, new ProcessLimits(TimeSpan.FromMinutes(10), 1024 * 1024)).ConfigureAwait(false);
            if (result.ExitCode != 0 || !File.Exists(output.TempPath) || new FileInfo(output.TempPath).Length == 0)
                throw new ToolException($"7-Zip did not complete the {extension} archive (exit {result.ExitCode}). No output was saved.");
            c.Message = Handlers.ArchiveMessage(archive.added, new FileInfo(output.TempPath).Length, archive.skipped);
        }
        finally { ContextObjects.DeleteContextStaging(work); }
    }

    static async Task<(int added, List<string> skipped)> WriteTar(JobContext c, Stream stream, long? maxBytes, CancellationToken ct)
    {
        long total = Math.Max(1, c.Items.Sum(i => i.Size)), done = 0, actual = 0;
        var names = new HashSet<string>(StringComparer.Ordinal);
        var skipped = new List<string>();
        int added = 0;
        await using (var tar = new TarWriter(stream, TarEntryFormat.Pax, leaveOpen: true))
        {
            for (int i = 0; i < c.Items.Count; i++)
            {
                var item = c.Items[i];
                c.ReportBatchProgress(i, item.Name);
                ct.ThrowIfCancellationRequested();
                await using var file = Handlers.OpenForArchive(item, skipped);
                if (file is null) { done += item.Size; c.ReportBatchProgress(i + 1, item.Name); continue; }
                var name = item.RelativePath.Replace('\\', '/');
                for (int n = 2; !names.Add(name); n++) name = $"{Path.GetFileNameWithoutExtension(item.RelativePath)} ({n}){item.Ext}";
                long length = file.Length;
                actual += length;
                if (actual > maxBytes) throw new ToolException("Select at most 2 GiB of files.");
                await using var data = new FixedLengthStream(file, length, (int k) =>
                {
                    done += k;
                    c.Progress.Report(Math.Min(0.99, (double)done / total));
                });
                var entry = new PaxTarEntry(TarEntryType.RegularFile, name)
                {
                    DataStream = data,
                    ModificationTime = File.GetLastWriteTimeUtc(item.Path),
                };
                await tar.WriteEntryAsync(entry, ct).ConfigureAwait(false);
                added++;
                c.ReportBatchProgress(i + 1, item.Name);
            }
        }
        return (added, skipped);
    }

    /// <summary>
    /// Reads exactly <c>length</c> bytes for a tar entry, whose size is written before its data: a file that grows
    /// while it's read (a log) is cut at that size and one that shrinks is padded with zeros, so the archive stays
    /// valid. Reports each read so a large file shows progress.
    /// </summary>
    sealed class FixedLengthStream(Stream inner, long length, Action<int> read) : Stream
    {
        long _pos;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _pos; set { if (value != _pos) throw new NotSupportedException(); } }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            int want = (int)Math.Min(buffer.Length, length - _pos);
            if (want <= 0) return 0;
            int n = inner.Read(buffer[..want]);
            return Advance(buffer[..want], n);
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            int want = (int)Math.Min(buffer.Length, length - _pos);
            if (want <= 0) return 0;
            int n = await inner.ReadAsync(buffer[..want], ct).ConfigureAwait(false);
            return Advance(buffer.Span[..want], n);
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
            ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
        int Advance(Span<byte> want, int n)
        {
            if (n == 0) { want.Clear(); n = want.Length; } // the file shrank: pad
            _pos += n;
            read(n);
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>.tar, .tar.gz/.tgz into a new folder; a plain .gz decompresses to its inner file.</summary>
    public static async Task ExtractTar(JobContext c, CancellationToken ct)
    {
        bool gz = c.Item.Format == "gzip";
        bool tarInside = !gz || c.Item.Ext == ".tgz" || c.Item.Stem.EndsWith(".tar", StringComparison.OrdinalIgnoreCase);
        if (!tarInside)
        {
            var o = c.NewOutputIn(c.Item.Dir, Path.GetFileNameWithoutExtension(c.Item.Stem), Path.GetExtension(c.Item.Stem));
            await using var src = File.OpenRead(c.Item.Path);
            await using var unzip = new GZipStream(src, CompressionMode.Decompress);
            await using var dst = new FileStream(o.TempPath, FileMode.CreateNew, FileAccess.Write);
            await CopyWithinAsync(unzip, dst, OutputPlanner.ExtractBudget(o.TempPath), o.TempPath, ct).ConfigureAwait(false);
            return;
        }
        var stem = c.Item.Stem.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(c.Item.Stem) : c.Item.Stem;
        var folder = c.NewOutputIn(c.Item.Dir, stem, "", folder: true);
        await using var file = File.OpenRead(c.Item.Path);
        Stream s = gz ? new GZipStream(file, CompressionMode.Decompress) : file;
        await using (s)
        {
            var progress = new SyncProgress<int>(_ => c.Progress.Report(Math.Min(0.99, (double)file.Position / Math.Max(1, c.Item.Size))));
            await ExtractTarAsync(s, folder.TempPath, OutputPlanner.ExtractBudget(folder.TempPath), progress, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Extracts a tar stream into <paramref name="destDir"/>, writing at most <paramref name="budget"/> bytes.
    /// Paths that would land outside it are refused; links and devices are skipped.
    /// </summary>
    public static async Task ExtractTarAsync(Stream tar, string destDir, long budget, IProgress<int>? progress, CancellationToken ct)
    {
        var dest = Path.GetFullPath(destDir) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(dest);
        using var reader = new TarReader(tar);
        long written = 0;
        int n = 0;
        while (await reader.GetNextEntryAsync(copyData: false, ct).ConfigureAwait(false) is { } e)
        {
            var full = Path.GetFullPath(Path.Combine(dest, e.Name));
            if (!full.StartsWith(dest, StringComparison.OrdinalIgnoreCase))
                throw new ToolException($"CtxDrop did not extract an unsafe path in the archive: {e.Name}");
            switch (e.EntryType)
            {
                case TarEntryType.Directory:
                    Directory.CreateDirectory(full);
                    break;
                case TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile:
                    // The entry's size is in its header, so an oversized one is refused before any of it is written.
                    written += e.Length;
                    if (written > budget) throw OutputPlanner.NoRoomToExtract(dest);
                    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    await e.ExtractToFileAsync(full, overwrite: false, ct).ConfigureAwait(false);
                    break;
                default: continue; // links and devices are skipped on purpose
            }
            if (++n % 20 == 0) progress?.Report(n);
        }
    }

    /// <summary>Copies a stream whose length isn't known ahead (a decompressor), stopping once it passes <paramref name="budget"/> bytes.</summary>
    public static async Task CopyWithinAsync(Stream src, Stream dst, long budget, string destPath, CancellationToken ct)
    {
        var buffer = new byte[1 << 16];
        long written = 0;
        int n;
        while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            written += n;
            if (written > budget) throw OutputPlanner.NoRoomToExtract(destPath);
            await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
        }
    }

    public static Task ListZip(JobContext c, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(c.Item.Path);
        var files = zip.Entries.Where(e => !e.FullName.EndsWith('/')).ToList();
        var sb = new StringBuilder();
        foreach (var e in files)
        {
            ct.ThrowIfCancellationRequested();
            sb.AppendLine(CultureInfo.InvariantCulture, $"{Fmt.Bytes(e.Length),10}  {e.FullName}");
        }
        c.ClipboardText = sb.ToString().TrimEnd();
        c.Message = $"{Fmt.Plural(files.Count, "file")}, {Fmt.Bytes(files.Sum(e => e.Length))} unpacked";
        return Task.CompletedTask;
    }

    public static async Task PeInfo(JobContext c, CancellationToken ct)
    {
        var head = new byte[8192];
        int read;
        await using (var fs = File.OpenRead(c.Item.Path)) read = await fs.ReadAtLeastAsync(head, head.Length, false, ct).ConfigureAwait(false);
        var pe = FileTools.ReadPe(head.AsSpan(0, read)) ?? throw new ToolException("Not a Windows program or library.");
        FileVersionInfo? v = null;
        try { v = FileVersionInfo.GetVersionInfo(c.Item.Path); } catch (FileNotFoundException) { }
        c.ClipboardText = FileTools.DescribePe(pe, v, c.Item.Name).TrimEnd();
        c.Message = $"{(pe.IsDll ? "DLL" : "Program")} · {pe.Machine}" + (pe.DotNet ? " · .NET" : "") + (v?.FileVersion is { Length: > 0 } fv ? $" · {fv}" : "");
    }
}

/// <summary>IProgress that reports on the calling thread (no SynchronizationContext hop per buffer).</summary>
internal sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
