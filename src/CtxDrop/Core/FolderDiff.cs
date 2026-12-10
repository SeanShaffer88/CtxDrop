using System.Net;
using System.Text;

namespace CtxDrop.Core;

/// <summary>
/// Compares two folder trees by relative path: files only in one of them, files that differ, files that match.
/// Hidden/system files and linked folders are skipped, as when dropping a folder.
/// </summary>
public static class FolderDiff
{
    public enum Change { OnlyA, OnlyB, Changed, Same }

    public sealed record Entry(string Path, Change Change, long SizeA, long SizeB);

    public sealed record Result(string RootA, string RootB, List<Entry> Entries, List<string> Problems)
    {
        public int Count(Change c) => Entries.Count(e => e.Change == c);
        public bool Identical => Entries.All(e => e.Change == Change.Same);
    }

    /// <summary>A folder's name for titles and file names; a drive root becomes "D drive".</summary>
    public static string DisplayName(string root)
    {
        var t = root.TrimEnd('\\', '/');
        var n = Path.GetFileName(t);
        return n.Length > 0 ? n : t.TrimEnd(':') + " drive";
    }

    /// <summary>Most files walked per folder; beyond this the comparison is refused.</summary>
    public const int MaxFiles = 200_000;

    /// <summary>Files under <paramref name="root"/> by relative path (case-insensitive, as Windows treats them).</summary>
    public static Dictionary<string, FileInfo> Walk(string root, List<string> problems, CancellationToken ct, int maxFiles = MaxFiles)
    {
        var files = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(root));
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();
            FileSystemInfo[] entries;
            try { entries = dir.GetFileSystemInfos(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"CtxDrop cannot read folder: {dir.FullName}");
                continue;
            }
            foreach (var e in entries)
            {
                if ((e.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                if (e is DirectoryInfo d) { if (d.LinkTarget == null) stack.Push(d); continue; }
                if (e is not FileInfo f) continue;
                if (files.Count >= maxFiles)
                    throw new ToolException(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "{0} has more than {1:N0} files, too many to compare.", DisplayName(root), maxFiles));
                files[Path.GetRelativePath(root, f.FullName)] = f;
            }
        }
        return files;
    }

    /// <summary>
    /// Compares the two trees. With <paramref name="content"/>, same-size files are compared byte by byte;
    /// without it, a different size or modified time (2 s apart or more) counts as changed.
    /// </summary>
    public static async Task<Result> CompareAsync(string rootA, string rootB, bool content, IProgress<double>? progress, CancellationToken ct)
    {
        var problems = new List<string>();
        var a = Walk(rootA, problems, ct);
        var b = Walk(rootB, problems, ct);
        progress?.Report(0.1);
        var paths = a.Keys.Union(b.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        long toRead = content ? paths.Where(p => a.TryGetValue(p, out var fa) && b.TryGetValue(p, out var fb) && fa.Length == fb.Length)
            .Sum(p => a[p].Length) : 0;
        long read = 0;
        var entries = new List<Entry>(paths.Count);
        foreach (var p in paths)
        {
            ct.ThrowIfCancellationRequested();
            bool inA = a.TryGetValue(p, out var fa), inB = b.TryGetValue(p, out var fb);
            if (!inB) { entries.Add(new Entry(p, Change.OnlyA, fa!.Length, -1)); continue; }
            if (!inA) { entries.Add(new Entry(p, Change.OnlyB, -1, fb!.Length)); continue; }
            bool same;
            if (fa!.Length != fb!.Length) same = false;
            else if (!content) same = Math.Abs((fa.LastWriteTimeUtc - fb.LastWriteTimeUtc).TotalSeconds) < 2;
            else
            {
                try { same = await SameContentAsync(fa.FullName, fb.FullName, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    problems.Add($"CtxDrop cannot read {p}: {ex.Message}");
                    same = false;
                }
                read += fa.Length;
                if (toRead > 0) progress?.Report(0.1 + 0.8 * read / toRead);
            }
            entries.Add(new Entry(p, same ? Change.Same : Change.Changed, fa.Length, fb.Length));
        }
        return new Result(rootA, rootB, entries, problems);
    }

    public static async Task<bool> SameContentAsync(string pathA, string pathB, CancellationToken ct)
    {
        const int Size = 1 << 20;
        await using var sa = new FileStream(pathA, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, Size, FileOptions.SequentialScan | FileOptions.Asynchronous);
        await using var sb = new FileStream(pathB, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, Size, FileOptions.SequentialScan | FileOptions.Asynchronous);
        if (sa.Length != sb.Length) return false;
        var ba = new byte[Size]; var bb = new byte[Size];
        while (true)
        {
            int na = await sa.ReadAtLeastAsync(ba, Size, throwOnEndOfStream: false, ct).ConfigureAwait(false);
            int nb = await sb.ReadAtLeastAsync(bb, Size, throwOnEndOfStream: false, ct).ConfigureAwait(false);
            if (na != nb || !ba.AsSpan(0, na).SequenceEqual(bb.AsSpan(0, nb))) return false;
            if (na < Size) return true;
        }
    }

    /// <summary>Text of a small file that looks like text (no NUL bytes), else null.</summary>
    public static string? SmallText(string path, long maxBytes = 1 << 20)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Length > maxBytes) return null;
            var bytes = File.ReadAllBytes(path);
            bool utf16 = bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF));
            if (!utf16 && bytes.AsSpan(0, Math.Min(bytes.Length, 8192)).Contains((byte)0)) return null;
            return TextOps.Decode(bytes).Text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Report page: counts, the list of differing files, and line changes for changed text files.</summary>
    public static string Html(Result r, IReadOnlyList<(string Path, string Unified, TextDiff.Summary Summary)> textDiffs, bool content)
    {
        string E(string t) => WebUtility.HtmlEncode(t);
        string nameA = DisplayName(r.RootA), nameB = DisplayName(r.RootB);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("""
<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
<meta name="viewport" content="width=device-width, initial-scale=1">
""");
        sb.Append("<title>").Append(E(nameA)).Append(" vs ").Append(E(nameB)).Append("</title>\n");
        sb.Append("""
<style>
:root{color-scheme:light dark;--add:#e6ffec;--del:#ffebe9;--chg:#fff8c5;--ln:#6e7781;--bd:#d0d7de;--gap:#f6f8fa}
@media (prefers-color-scheme:dark){:root{--add:#12261e;--del:#2d1517;--chg:#2e2a12;--ln:#8b949e;--bd:#30363d;--gap:#161b22}}
body{font:14px/1.45 "Segoe UI",system-ui,sans-serif;margin:0;padding:16px 20px}
h1{font-size:18px;margin:0 0 4px}h2{font-size:15px;margin:22px 0 8px}.sum{color:var(--ln);margin:0 0 14px}
.paths{color:var(--ln);font-size:12.5px;margin:0 0 10px;word-break:break-all}
table{border-collapse:collapse;width:100%;border:1px solid var(--bd)}
th,td{text-align:left;padding:3px 10px;border-bottom:1px solid var(--bd)}th{font-weight:600}
td.p{font-family:Consolas,"Cascadia Mono",monospace;font-size:12.5px;overflow-wrap:anywhere}td.s,th.s{text-align:right;white-space:nowrap}td.s{color:var(--ln)}
tr.a td.k{background:var(--del)}tr.b td.k{background:var(--add)}tr.c td.k{background:var(--chg)}td.k{white-space:nowrap}
details{border:1px solid var(--bd);margin:6px 0}summary{cursor:pointer;padding:4px 10px;font-family:Consolas,"Cascadia Mono",monospace;font-size:12.5px}
pre{margin:0;padding:6px 10px;font:12.5px/1.5 Consolas,"Cascadia Mono",monospace;white-space:pre-wrap;overflow-wrap:anywhere;border-top:1px solid var(--bd)}
pre span.d{background:var(--del);display:block}pre span.i{background:var(--add);display:block}pre span.h{color:var(--ln);display:block}
</style></head><body>
""");
        sb.Append("<h1>").Append(E(nameA)).Append(" → ").Append(E(nameB)).Append("</h1>\n");
        sb.Append("<p class=\"paths\">").Append(E(r.RootA)).Append("<br>").Append(E(r.RootB)).Append("</p>\n<p class=\"sum\">");
        sb.Append(string.Format(inv, "{0:N0} changed, {1:N0} only in {2}, {3:N0} only in {4}, {5:N0} the same.",
            r.Count(Change.Changed), r.Count(Change.OnlyA), E(nameA), r.Count(Change.OnlyB), E(nameB), r.Count(Change.Same)));
        sb.Append(content ? " Files of the same size were compared byte by byte." : " Compared by size and modified time only.");
        sb.Append(" Hidden and system files are skipped.</p>\n");
        foreach (var pr in r.Problems.Take(50)) sb.Append("<p class=\"sum\">⚠ ").Append(E(pr)).Append("</p>\n");

        var diff = r.Entries.Where(e => e.Change != Change.Same).ToList();
        if (diff.Count > 0)
        {
            sb.Append("<table><tr><th></th><th>File</th><th class=\"s\">").Append(E(nameA)).Append("</th><th class=\"s\">").Append(E(nameB)).Append("</th></tr>\n");
            foreach (var e in diff)
            {
                var (cls, label) = e.Change switch
                {
                    Change.OnlyA => ("a", "only in " + nameA),
                    Change.OnlyB => ("b", "only in " + nameB),
                    _ => ("c", "changed"),
                };
                sb.Append("<tr class=\"").Append(cls).Append("\"><td class=\"k\">").Append(E(label)).Append("</td><td class=\"p\">").Append(E(e.Path))
                  .Append("</td><td class=\"s\">").Append(e.SizeA >= 0 ? Fmt.Bytes(e.SizeA) : "")
                  .Append("</td><td class=\"s\">").Append(e.SizeB >= 0 ? Fmt.Bytes(e.SizeB) : "").Append("</td></tr>\n");
            }
            sb.Append("</table>\n");
        }
        if (textDiffs.Count > 0)
        {
            sb.Append("<h2>Changed lines in text files</h2>\n");
            foreach (var (path, unified, s) in textDiffs)
            {
                sb.Append("<details><summary>").Append(E(path)).Append(string.Format(inv, " &nbsp;+{0} −{1}", s.Added, s.Removed)).Append("</summary><pre>");
                foreach (var line in unified.Split('\n'))
                {
                    if (line.Length == 0) continue;
                    var cls = line.StartsWith("@@", StringComparison.Ordinal) ? "h" : line[0] == '+' ? "i" : line[0] == '-' ? "d" : null;
                    if (cls == null) sb.Append(E(line)).Append('\n');
                    else sb.Append("<span class=\"").Append(cls).Append("\">").Append(E(line)).Append("</span>");
                }
                sb.Append("</pre></details>\n");
            }
        }
        sb.Append("</body></html>\n");
        return sb.ToString();
    }
}
