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
        var buffer = new byte[1 << 20];
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            1 << 16, FileOptions.SequentialScan | FileOptions.Asynchronous);
        Crc32? crc = algo == "crc32" ? new Crc32() : null;
        using var h = crc is null ? IncrementalHash.CreateHash(algo switch
        {
            "sha1" => HashAlgorithmName.SHA1,
            "md5" => HashAlgorithmName.MD5,
            "sha512" => HashAlgorithmName.SHA512,
            "sha256" => HashAlgorithmName.SHA256,
            _ => throw new ArgumentException($"Unknown hash '{algo}'."),
        }) : null;
        int n;
        while ((n = await fs.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (crc != null) crc.Append(buffer.AsSpan(0, n)); else h!.AppendData(buffer, 0, n);
            read?.Report(n);
        }
        return crc != null ? crc.Value.ToString("x8", CultureInfo.InvariantCulture) : Convert.ToHexString(h!.GetHashAndReset()).ToLowerInvariant();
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
        var (text, enc) = TextOps.Decode(await File.ReadAllBytesAsync(c.Item.Path, ct).ConfigureAwait(false));
        var result = f(text);
        if (result == text) { c.Skip("Nothing to change"); return; }
        await File.WriteAllTextAsync(c.NewSuffixed(suffix, c.Item.Ext).TempPath, result, SameEncoding(enc), ct).ConfigureAwait(false);
    }

    public static Task Lines(JobContext c, CancellationToken ct)
    {
        var op = c.Str("lines") is { Length: > 0 } s ? s : "sort";
        return Transform(c, ct, "_" + op, t => TextTools.Lines(t, op));
    }

    public static Task Case(JobContext c, CancellationToken ct)
    {
        var op = c.Str("case") is { Length: > 0 } s ? s : "lower";
        return Transform(c, ct, "_" + op, t => TextTools.Case(t, op));
    }

    public static async Task Extract(JobContext c, CancellationToken ct)
    {
        var what = c.Str("extract") is { Length: > 0 } s ? s : "emails";
        var found = TextTools.Extract(TextOps.Decode(await File.ReadAllBytesAsync(c.Item.Path, ct).ConfigureAwait(false)).Text, what);
        if (found.Count == 0) { c.Skip("None found"); return; }
        var o = c.NewSuffixed("_" + what, ".txt");
        await File.WriteAllTextAsync(o.TempPath, string.Join(Environment.NewLine, found) + Environment.NewLine, Utf8NoBom, ct).ConfigureAwait(false);
        c.Message = $"{found.Count} found";
    }

    public static async Task StripHtml(JobContext c, CancellationToken ct)
    {
        var text = TextTools.StripHtml(TextOps.Decode(await File.ReadAllBytesAsync(c.Item.Path, ct).ConfigureAwait(false)).Text);
        await File.WriteAllTextAsync(c.NewOutput(".txt", "_text").TempPath, text, Utf8NoBom, ct).ConfigureAwait(false);
    }

    public static async Task Stats(JobContext c, CancellationToken ct)
    {
        var s = TextTools.Count(TextOps.Decode(await File.ReadAllBytesAsync(c.Item.Path, ct).ConfigureAwait(false)).Text);
        var inv = CultureInfo.InvariantCulture;
        c.ClipboardText = string.Format(inv, "{0}: {1:N0} lines, {2:N0} words, {3:N0} characters ({4:N0} without spaces)",
            c.Item.Name, s.Lines, s.Words, s.Chars, s.CharsNoSpaces);
        c.Message = string.Format(inv, "{0:N0} words · {1:N0} lines", s.Words, s.Lines);
    }

    public static async Task Codec(JobContext c, CancellationToken ct)
    {
        var op = c.Str("codec") is { Length: > 0 } s ? s : "base64";
        if (c.Item.Size > 64L << 20) throw new ToolException("Files over 64 MB aren't supported here.");
        byte[] result;
        try { result = TextTools.Codec(await File.ReadAllBytesAsync(c.Item.Path, ct).ConfigureAwait(false), op); }
        catch (FormatException) { throw new ToolException(op.StartsWith("hex", StringComparison.Ordinal) ? "This isn't valid hex text." : "This isn't valid Base64 text."); }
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
        foreach (var item in c.Items)
        {
            last = await FileTools.HashFileAsync(item.Path, algo, progress, ct).ConfigureAwait(false);
            sb.AppendLine(c.Items.Count == 1 ? last : $"{last}  {item.RelativePath}");
        }
        c.ClipboardText = sb.ToString().TrimEnd();
        c.Message = c.Items.Count == 1 ? $"{FileTools.AlgoLabel(algo)} {last}" : $"{c.Items.Count} hashes";
    }

    /// <summary>A sha256sum-compatible checksum file beside the files ("hash *path", forward slashes).</summary>
    public static async Task Manifest(JobContext c, CancellationToken ct)
    {
        var progress = ByteProgress(c);
        var sb = new StringBuilder();
        foreach (var item in c.Items.OrderBy(i => i.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            var hash = await FileTools.HashFileAsync(item.Path, "sha256", progress, ct).ConfigureAwait(false);
            sb.Append(hash).Append(" *").Append(item.RelativePath.Replace('\\', '/')).Append('\n');
        }
        var o = c.NewOutputIn(c.Item.BaseDir, Handlers.BatchStem(c), ".sha256");
        await File.WriteAllTextAsync(o.TempPath, sb.ToString(), Utf8NoBom, ct).ConfigureAwait(false);
        c.Message = Fmt.Plural(c.Items.Count, "file");
    }

    public static async Task Report(JobContext c, CancellationToken ct)
    {
        var stem = Handlers.BatchStem(c);
        var text = FileTools.Report(c.Items.Select(i => (i.RelativePath, i.Size)).ToList(), $"Size report: {stem}");
        var o = c.NewOutputIn(c.Item.BaseDir, stem + " size report", ".txt");
        await File.WriteAllTextAsync(o.TempPath, text, Utf8NoBom, ct).ConfigureAwait(false);
        c.Message = $"{Fmt.Plural(c.Items.Count, "file")}, {Fmt.Bytes(c.Items.Sum(i => i.Size))}";
    }

    public static async Task Duplicates(JobContext c, CancellationToken ct)
    {
        // Only same-size files can match; hash those.
        var candidates = c.Items.Where(i => i.Size > 0).GroupBy(i => i.Size).Where(g => g.Count() > 1).SelectMany(g => g).ToList();
        long total = Math.Max(1, candidates.Sum(i => i.Size)), done = 0;
        var byHash = new Dictionary<string, List<InputItem>>();
        foreach (var item in candidates)
        {
            var h = await FileTools.HashFileAsync(item.Path, "sha256", null, ct).ConfigureAwait(false);
            if (!byHash.TryGetValue(h, out var list)) byHash[h] = list = [];
            list.Add(item);
            done += item.Size;
            c.Progress.Report(Math.Min(0.99, (double)done / total));
        }
        var groups = byHash.Values.Where(l => l.Count > 1).OrderByDescending(l => l[0].Size * (l.Count - 1)).ToList();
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
        long total = Math.Max(1, c.Items.Sum(i => i.Size)), done = 0;
        var names = new HashSet<string>(StringComparer.Ordinal);
        await using (var fs = new FileStream(o.TempPath, FileMode.CreateNew, FileAccess.Write))
        await using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
        await using (var tar = new TarWriter(gz, TarEntryFormat.Pax, leaveOpen: false))
        {
            foreach (var item in c.Items)
            {
                ct.ThrowIfCancellationRequested();
                var name = item.RelativePath.Replace('\\', '/');
                for (int n = 2; !names.Add(name); n++) name = $"{Path.GetFileNameWithoutExtension(item.RelativePath)} ({n}){item.Ext}";
                await tar.WriteEntryAsync(item.Path, name, ct).ConfigureAwait(false);
                done += item.Size;
                c.Progress.Report(Math.Min(0.99, (double)done / total));
            }
        }
        c.Message = $"{Fmt.Plural(c.Items.Count, "file")} → {Fmt.Bytes(new FileInfo(o.TempPath).Length)}";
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
            await unzip.CopyToAsync(dst, ct).ConfigureAwait(false);
            return;
        }
        var stem = c.Item.Stem.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(c.Item.Stem) : c.Item.Stem;
        var folder = c.NewOutputIn(c.Item.Dir, stem, "", folder: true);
        var dest = Path.GetFullPath(folder.TempPath) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(dest);
        await using var file = File.OpenRead(c.Item.Path);
        Stream s = gz ? new GZipStream(file, CompressionMode.Decompress) : file;
        await using (s)
        {
            using var reader = new TarReader(s);
            int n = 0;
            while (await reader.GetNextEntryAsync(copyData: false, ct).ConfigureAwait(false) is { } e)
            {
                var full = Path.GetFullPath(Path.Combine(dest, e.Name));
                if (!full.StartsWith(dest, StringComparison.OrdinalIgnoreCase))
                    throw new ToolException($"Blocked unsafe path in archive: {e.Name}");
                switch (e.EntryType)
                {
                    case TarEntryType.Directory:
                        Directory.CreateDirectory(full);
                        break;
                    case TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile:
                        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                        await e.ExtractToFileAsync(full, overwrite: false, ct).ConfigureAwait(false);
                        break;
                    default: continue; // links and devices are skipped on purpose
                }
                if (++n % 20 == 0) c.Progress.Report(Math.Min(0.99, (double)file.Position / Math.Max(1, c.Item.Size)));
            }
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
