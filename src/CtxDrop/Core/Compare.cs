using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace CtxDrop.Core;

/// <summary>Line and word differences (Myers' O(ND) algorithm), with unified and side-by-side HTML output.</summary>
public static partial class TextDiff
{
    public enum Op { Same, Removed, Added }

    /// <summary>One line of the edit script: A/B are 0-based line indexes (-1 when the line isn't on that side).</summary>
    public readonly record struct Edit(Op Op, int A, int B);

    /// <summary>
    /// Above this many differing lines, everything between the common start and end is reported as one replaced
    /// block (bounds memory at O(D²) and time at O((N+M)·D)). Still a valid edit script, just not the shortest.
    /// </summary>
    public const int MaxEditDistance = 4000;

    public static string[] SplitLines(string text)
    {
        var t = text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (t.EndsWith('\n')) t = t[..^1];
        return t.Length == 0 ? [] : t.Split('\n');
    }

    /// <summary>Line edit script turning <paramref name="a"/> into <paramref name="b"/>.</summary>
    public static List<Edit> Lines(IReadOnlyList<string> a, IReadOnlyList<string> b, bool ignoreSpace = false, bool ignoreCase = false,
        CancellationToken ct = default)
    {
        string Key(string s)
        {
            if (ignoreSpace) s = SpaceRun().Replace(s.Trim(), " ");
            return ignoreCase ? s.ToLowerInvariant() : s;
        }
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        int Id(string s) { var k = Key(s); if (!ids.TryGetValue(k, out var v)) ids[k] = v = ids.Count; return v; }
        return Diff(a.Select(Id).ToArray(), b.Select(Id).ToArray(), ct);
    }

    /// <summary>Myers diff over symbol ids, after trimming the common prefix and suffix.</summary>
    public static List<Edit> Diff(int[] a, int[] b, CancellationToken ct = default)
    {
        int pre = 0;
        while (pre < a.Length && pre < b.Length && a[pre] == b[pre]) pre++;
        int suf = 0;
        while (suf < a.Length - pre && suf < b.Length - pre && a[^(suf + 1)] == b[^(suf + 1)]) suf++;

        var result = new List<Edit>(Math.Max(a.Length, b.Length));
        for (int i = 0; i < pre; i++) result.Add(new Edit(Op.Same, i, i));
        Middle(a, b, pre, a.Length - suf, pre, b.Length - suf, result, ct);
        for (int i = 0; i < suf; i++) result.Add(new Edit(Op.Same, a.Length - suf + i, b.Length - suf + i));
        return result;
    }

    static void Middle(int[] a, int[] b, int a0, int a1, int b0, int b1, List<Edit> output, CancellationToken ct)
    {
        int n = a1 - a0, m = b1 - b0;
        if (n == 0 || m == 0)
        {
            for (int i = a0; i < a1; i++) output.Add(new Edit(Op.Removed, i, -1));
            for (int j = b0; j < b1; j++) output.Add(new Edit(Op.Added, -1, j));
            return;
        }
        int max = Math.Min(n + m, MaxEditDistance);
        int offset = max + 1;
        var v = new int[2 * max + 3];
        var trace = new List<int[]>();
        int found = -1;
        for (int d = 0; d <= max && found < 0; d++)
        {
            ct.ThrowIfCancellationRequested(); // each pass is at most O(n + m)
            // Keep only the diagonals reachable at this d (2d+1 values) to bound memory at O(D²).
            var snap = new int[2 * d + 1];
            for (int k = -d; k <= d; k += 2)
            {
                int x = k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1]) ? v[offset + k + 1] : v[offset + k - 1] + 1;
                int y = x - k;
                while (x < n && y < m && a[a0 + x] == b[b0 + y]) { x++; y++; }
                v[offset + k] = x;
                if (x >= n && y >= m) { found = d; }
            }
            for (int k = -d; k <= d; k++) snap[k + d] = v[offset + k];
            trace.Add(snap);
        }
        if (found < 0)
        {
            // Too different: report it as one replaced block.
            for (int i = a0; i < a1; i++) output.Add(new Edit(Op.Removed, i, -1));
            for (int j = b0; j < b1; j++) output.Add(new Edit(Op.Added, -1, j));
            return;
        }

        // Walk back through the trace.
        var rev = new List<Edit>();
        int cx = n, cy = m;
        for (int d = found; d > 0; d--)
        {
            var prev = trace[d - 1];
            int k = cx - cy;
            int Prev(int kk) => kk < -(d - 1) || kk > d - 1 ? -1 : prev[kk + d - 1];
            bool down = k == -d || (k != d && Prev(k - 1) < Prev(k + 1));
            int pk = down ? k + 1 : k - 1;
            int px = Prev(pk), py = px - pk;
            int sx = down ? px : px + 1, sy = sx - k;
            while (cx > sx && cy > sy) { cx--; cy--; rev.Add(new Edit(Op.Same, a0 + cx, b0 + cy)); }
            if (down) rev.Add(new Edit(Op.Added, -1, b0 + py));
            else rev.Add(new Edit(Op.Removed, a0 + px, -1));
            cx = px; cy = py;
        }
        while (cx > 0 && cy > 0) { cx--; cy--; rev.Add(new Edit(Op.Same, a0 + cx, b0 + cy)); }
        rev.Reverse();
        output.AddRange(rev);
    }

    public sealed record Summary(int Added, int Removed, int Same)
    {
        public bool Identical => Added == 0 && Removed == 0;
    }

    public static Summary Summarize(IReadOnlyList<Edit> edits) =>
        new(edits.Count(e => e.Op == Op.Added), edits.Count(e => e.Op == Op.Removed), edits.Count(e => e.Op == Op.Same));

    /// <summary>Unified diff (as from diff -u) with 3 lines of context.</summary>
    public static string Unified(IReadOnlyList<string> a, IReadOnlyList<string> b, IReadOnlyList<Edit> edits, string nameA, string nameB, int context = 3)
    {
        var sb = new StringBuilder();
        sb.Append("--- ").Append(nameA).Append('\n').Append("+++ ").Append(nameB).Append('\n');
        foreach (var (start, end) in Hunks(edits, context))
        {
            var h = edits.Skip(start).Take(end - start).ToList();
            int aStart = h.FirstOrDefault(e => e.A >= 0) is { A: >= 0 } fa ? fa.A : PrevA(edits, start);
            int bStart = h.FirstOrDefault(e => e.B >= 0) is { B: >= 0 } fb ? fb.B : PrevB(edits, start);
            int aCount = h.Count(e => e.Op != Op.Added), bCount = h.Count(e => e.Op != Op.Removed);
            sb.Append(CultureInfo.InvariantCulture, $"@@ -{(aCount == 0 ? aStart : aStart + 1)},{aCount} +{(bCount == 0 ? bStart : bStart + 1)},{bCount} @@\n");
            foreach (var e in h)
                sb.Append(e.Op switch { Op.Same => ' ', Op.Removed => '-', _ => '+' })
                  .Append(e.Op == Op.Added ? b[e.B] : a[e.A]).Append('\n');
        }
        return sb.ToString();
    }

    static int PrevA(IReadOnlyList<Edit> edits, int start) { for (int i = start - 1; i >= 0; i--) if (edits[i].A >= 0) return edits[i].A + 1; return 0; }
    static int PrevB(IReadOnlyList<Edit> edits, int start) { for (int i = start - 1; i >= 0; i--) if (edits[i].B >= 0) return edits[i].B + 1; return 0; }

    /// <summary>Ranges [start, end) of the edit script around changes, with <paramref name="context"/> unchanged lines each side.</summary>
    public static List<(int Start, int End)> Hunks(IReadOnlyList<Edit> edits, int context)
    {
        var hunks = new List<(int, int)>();
        int i = 0;
        while (i < edits.Count)
        {
            while (i < edits.Count && edits[i].Op == Op.Same) i++;
            if (i >= edits.Count) break;
            int start = Math.Max(0, i - context), end = i;
            while (end < edits.Count)
            {
                if (edits[end].Op != Op.Same) { end++; continue; }
                int run = end;
                while (run < edits.Count && edits[run].Op == Op.Same) run++;
                if (run < edits.Count && run - end <= 2 * context) { end = run; continue; }
                end = Math.Min(run, end + context);
                break;
            }
            if (hunks.Count > 0 && hunks[^1].Item2 >= start) hunks[^1] = (hunks[^1].Item1, end);
            else hunks.Add((start, end));
            i = end;
        }
        return hunks;
    }

    /// <summary>Side-by-side HTML report. Everything from the files is HTML-encoded; the page has no scripts.</summary>
    public static string Html(IReadOnlyList<string> a, IReadOnlyList<string> b, IReadOnlyList<Edit> edits, string nameA, string nameB, string? note = null)
    {
        var s = Summarize(edits);
        var sb = new StringBuilder();
        string E(string t) => WebUtility.HtmlEncode(t);
        sb.Append("""
<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
<meta name="viewport" content="width=device-width, initial-scale=1">
""");
        sb.Append("<title>").Append(E(nameA)).Append(" vs ").Append(E(nameB)).Append("</title>\n");
        sb.Append("""
<style>
:root{color-scheme:light dark;--add:#e6ffec;--addw:#abf2bc;--del:#ffebe9;--delw:#ff8182;--gap:#f6f8fa;--ln:#6e7781;--bd:#d0d7de}
@media (prefers-color-scheme:dark){:root{--add:#12261e;--addw:#1f6f3a;--del:#2d1517;--delw:#8e1519;--gap:#161b22;--ln:#8b949e;--bd:#30363d}}
body{font:14px/1.45 "Segoe UI",system-ui,sans-serif;margin:0;padding:16px 20px}
h1{font-size:18px;margin:0 0 4px}.sum{color:var(--ln);margin:0 0 14px}.sum b.a{color:#1a7f37}.sum b.r{color:#cf222e}
table{border-collapse:collapse;width:100%;table-layout:fixed;font:12.5px/1.5 Consolas,"Cascadia Mono",monospace;border:1px solid var(--bd)}
th{font:600 13px "Segoe UI",sans-serif;text-align:left;padding:6px 8px;border-bottom:1px solid var(--bd);overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
td{padding:0 8px;vertical-align:top;white-space:pre-wrap;overflow-wrap:anywhere}
td.n{width:3.5em;color:var(--ln);text-align:right;user-select:none;padding-right:6px}
tr.c td.l,tr.c td.lr{background:transparent}.del{background:var(--del)}.add{background:var(--add)}
.del i{background:var(--delw);font-style:normal}.add i{background:var(--addw);font-style:normal}
tr.gap td{background:var(--gap);color:var(--ln);text-align:center;font:12px "Segoe UI",sans-serif;padding:3px}
col.n{width:3.5em}
</style></head><body>
""");
        sb.Append("<h1>").Append(E(nameA)).Append(" → ").Append(E(nameB)).Append("</h1>\n<p class=\"sum\">");
        sb.Append(s.Identical ? "No differences." : string.Format(CultureInfo.InvariantCulture,
            "<b class=\"a\">+{0}</b> added, <b class=\"r\">−{1}</b> removed, {2} unchanged lines.", s.Added, s.Removed, s.Same));
        if (note != null) sb.Append(' ').Append(E(note));
        sb.Append("</p>\n<table><colgroup><col class=\"n\"><col><col class=\"n\"><col></colgroup>\n<tr><th></th><th>")
          .Append(E(nameA)).Append("</th><th></th><th>").Append(E(nameB)).Append("</th></tr>\n");

        var hunks = Hunks(edits, 3);
        int shown = 0;
        foreach (var (start, end) in hunks)
        {
            if (start > shown) Gap(sb, start - shown);
            int i = start;
            while (i < end)
            {
                if (edits[i].Op == Op.Same)
                {
                    var e = edits[i++];
                    Row(sb, e.A, E(a[e.A]), "", e.B, E(b[e.B]), "");
                    continue;
                }
                // Pair a run of removals with the following run of additions as changed lines.
                var dels = new List<int>(); var adds = new List<int>();
                while (i < end && edits[i].Op == Op.Removed) dels.Add(edits[i++].A);
                while (i < end && edits[i].Op == Op.Added) adds.Add(edits[i++].B);
                for (int r = 0; r < Math.Max(dels.Count, adds.Count); r++)
                {
                    bool hasA = r < dels.Count, hasB = r < adds.Count;
                    string la = hasA ? E(a[dels[r]]) : "", lb = hasB ? E(b[adds[r]]) : "";
                    if (hasA && hasB) (la, lb) = Words(a[dels[r]], b[adds[r]]);
                    Row(sb, hasA ? dels[r] : -1, la, hasA ? "del" : "", hasB ? adds[r] : -1, lb, hasB ? "add" : "");
                }
            }
            shown = end;
        }
        if (edits.Count > shown && hunks.Count > 0) Gap(sb, edits.Count - shown);
        if (hunks.Count == 0 && edits.Count > 0) Gap(sb, edits.Count);
        sb.Append("</table>\n</body></html>\n");
        return sb.ToString();
    }

    static void Gap(StringBuilder sb, int n) =>
        sb.Append(CultureInfo.InvariantCulture, $"<tr class=\"gap\"><td colspan=\"4\">⋯ {n} unchanged line{(n == 1 ? "" : "s")} ⋯</td></tr>\n");

    static void Row(StringBuilder sb, int na, string a, string ca, int nb, string b, string cb)
    {
        sb.Append("<tr><td class=\"n\">").Append(na >= 0 ? (na + 1).ToString(CultureInfo.InvariantCulture) : "")
          .Append("</td><td").Append(ca.Length > 0 ? $" class=\"{ca}\"" : "").Append('>').Append(a)
          .Append("</td><td class=\"n\">").Append(nb >= 0 ? (nb + 1).ToString(CultureInfo.InvariantCulture) : "")
          .Append("</td><td").Append(cb.Length > 0 ? $" class=\"{cb}\"" : "").Append('>').Append(b).Append("</td></tr>\n");
    }

    /// <summary>A changed line pair, HTML-encoded, with the differing words wrapped in &lt;i&gt;.</summary>
    public static (string A, string B) Words(string a, string b)
    {
        var ta = TokenRegex().Matches(a).Select(m => m.Value).ToArray();
        var tb = TokenRegex().Matches(b).Select(m => m.Value).ToArray();
        if (ta.Length + tb.Length > 4000) return (WebUtility.HtmlEncode(a), WebUtility.HtmlEncode(b));
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        int Id(string s) { if (!ids.TryGetValue(s, out var v)) ids[s] = v = ids.Count; return v; }
        var edits = Diff(ta.Select(Id).ToArray(), tb.Select(Id).ToArray());
        var sa = new StringBuilder(); var sb2 = new StringBuilder();
        foreach (var e in edits)
        {
            switch (e.Op)
            {
                case Op.Same:
                    sa.Append(WebUtility.HtmlEncode(ta[e.A])); sb2.Append(WebUtility.HtmlEncode(tb[e.B])); break;
                case Op.Removed: sa.Append("<i>").Append(WebUtility.HtmlEncode(ta[e.A])).Append("</i>"); break;
                default: sb2.Append("<i>").Append(WebUtility.HtmlEncode(tb[e.B])).Append("</i>"); break;
            }
        }
        return (sa.ToString().Replace("</i><i>", ""), sb2.ToString().Replace("</i><i>", ""));
    }

    [GeneratedRegex(@"\w+|\s+|[^\w\s]", RegexOptions.None, 2000)] private static partial Regex TokenRegex();
    [GeneratedRegex(@"\s+", RegexOptions.None, 2000)] private static partial Regex SpaceRun();
}

/// <summary>Pixel comparison of two images.</summary>
public static class ImageDiff
{
    /// <param name="Slight">Pixels that differ, but only within the tolerance (not counted in <paramref name="Differing"/>).</param>
    public sealed record Result(long Differing, long Compared, Rectangle? Box, Size SizeA, Size SizeB, long Slight = 0)
    {
        /// <summary>Same size and every pixel the same (no tolerance needed).</summary>
        public bool Identical => Differing == 0 && Slight == 0 && SizeA == SizeB;
        /// <summary>Same size and nothing differs beyond the tolerance.</summary>
        public bool NoVisibleChange => Differing == 0 && SizeA == SizeB;
        public double Percent => Compared == 0 ? 0 : 100.0 * Differing / Compared;
        /// <summary>Percent for people: "<0.01%" rather than "0%" when a few pixels differ.</summary>
        public string PercentText => Differing > 0 && Percent < 0.01 ? "<0.01%"
            : Percent.ToString("0.##", CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>
    /// Compares the area both images cover. A pixel differs when any channel (alpha included) differs by more
    /// than <paramref name="tolerance"/>; pixels fully transparent in both images always match. Returns the result and a difference image: the first image faded
    /// to gray with differing pixels in red.
    /// </summary>
    public static (Result Result, Bitmap Diff) Compare(Bitmap a, Bitmap b, int tolerance, CancellationToken ct = default)
    {
        using var a32 = PixelOps.To32(a);
        using var b32 = PixelOps.To32(b);
        var pa = PixelOps.Read(a32);
        var pb = PixelOps.Read(b32);
        int w = Math.Min(a.Width, b.Width), h = Math.Min(a.Height, b.Height);
        var outPx = new int[w * h];
        long diff = 0, slight = 0;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
        for (int y = 0; y < h; y++)
        {
            ct.ThrowIfCancellationRequested();
            for (int x = 0; x < w; x++)
            {
                int p = pa[y * a.Width + x], q = pb[y * b.Width + x];
                // Fully transparent in both: the stored color is invisible (tools save it as black, white, anything).
                bool bothClear = ((p | q) & unchecked((int)0xFF000000)) == 0;
                bool differs = false;
                if (!bothClear && p != q)
                {
                    differs = Channel(p, q, 24) > tolerance || Channel(p, q, 16) > tolerance
                        || Channel(p, q, 8) > tolerance || Channel(p, q, 0) > tolerance;
                    if (!differs) slight++;
                }
                if (differs)
                {
                    diff++;
                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                    outPx[y * w + x] = unchecked((int)0xFFE5262B);
                }
                else
                {
                    int r = (p >> 16) & 0xFF, g = (p >> 8) & 0xFF, bl = p & 0xFF, al = (p >> 24) & 0xFF;
                    int l = (int)(0.2126 * r + 0.7152 * g + 0.0722 * bl);
                    l = 255 - (int)((255 - l) * 0.35 * al / 255.0); // faded toward white
                    outPx[y * w + x] = unchecked((int)0xFF000000) | (l << 16) | (l << 8) | l;
                }
            }
        }
        var bmp = new Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format32bppArgb);
        if (w > 0 && h > 0)
        {
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < h; y++) System.Runtime.InteropServices.Marshal.Copy(outPx, y * w, data.Scan0 + y * data.Stride, w); }
            finally { bmp.UnlockBits(data); }
        }
        Rectangle? box = maxX < 0 ? null : Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
        return (new Result(diff, (long)w * h, box, a.Size, b.Size, slight), bmp);
    }

    static int Channel(int p, int q, int shift) => Math.Abs(((p >> shift) & 0xFF) - ((q >> shift) & 0xFF));

    /// <summary>Three panels (first, difference, second) with captions; each panel at most <paramref name="maxPanel"/> px.</summary>
    public static Bitmap Sheet(Bitmap a, Bitmap diff, Bitmap b, Rectangle? box, string captionA, string captionDiff, string captionB, int maxPanel = 1600)
    {
        double k = Math.Min(1.0, maxPanel / (double)Math.Max(1, new[] { a.Width, a.Height, b.Width, b.Height }.Max()));
        Size Scaled(Bitmap x) => new(Math.Max(1, (int)Math.Round(x.Width * k)), Math.Max(1, (int)Math.Round(x.Height * k)));
        var sa = Scaled(a); var sd = Scaled(diff); var sb = Scaled(b);
        const int Gap = 12, Caption = 30;
        int width = sa.Width + sd.Width + sb.Width + Gap * 4;
        int height = Math.Max(sa.Height, Math.Max(sd.Height, sb.Height)) + Caption + Gap * 2;
        var sheet = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(sheet);
        g.Clear(Color.White);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using var font = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var text = new SolidBrush(Color.FromArgb(40, 40, 40));
        using var frame = new Pen(Color.FromArgb(208, 215, 222));
        using var mark = new Pen(Color.FromArgb(229, 38, 43), 2f);
        using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        int x = Gap;
        foreach (var (img, size, caption, isDiff) in new[] { (a, sa, captionA, false), (diff, sd, captionDiff, true), (b, sb, captionB, false) })
        {
            g.DrawString(caption, font, text, new RectangleF(x, Gap, size.Width, Caption - 6), fmt);
            var dest = new Rectangle(x, Gap + Caption, size.Width, size.Height);
            g.DrawImage(img, dest);
            g.DrawRectangle(frame, dest.X - 1, dest.Y - 1, dest.Width + 1, dest.Height + 1);
            if (isDiff && box is { } r)
                g.DrawRectangle(mark, dest.X + (float)(r.X * k) - 3, dest.Y + (float)(r.Y * k) - 3, (float)(r.Width * k) + 6, (float)(r.Height * k) + 6);
            x += size.Width + Gap;
        }
        return sheet;
    }
}

/// <summary>Handlers for image, text and document comparison.</summary>
internal static class CompareHandlers
{
    static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>Largest text compared (file size, or extracted document text in UTF-16 bytes).</summary>
    public const long MaxTextBytes = 64L * 1024 * 1024;
    public const int MaxLines = 2_000_000;
    /// <summary>Largest image compared, in pixels (each is held about three times as 32-bit pixels).</summary>
    public const long MaxPixels = 100_000_000;

    static async Task<string> ReadText(InputItem item, CancellationToken ct)
    {
        long size = new FileInfo(item.Path).Length;
        if (size > MaxTextBytes) throw TooLarge(item.Name, FormattableString.Invariant($"{size / (1024.0 * 1024):N1} MB"), TextLimit);
        return TextOps.Decode(await File.ReadAllBytesAsync(item.Path, ct).ConfigureAwait(false)).Text;
    }

    static readonly string TextLimit = FormattableString.Invariant($"{MaxTextBytes / (1024 * 1024)} MB");

    static ToolException TooLarge(string name, string actual, string limit) =>
        new(string.Format(CultureInfo.InvariantCulture, "{0} is too large to compare ({1}; the limit is {2}).", name, actual, limit));

    static void CheckPixels(InputItem item, Bitmap bmp)
    {
        long px = (long)bmp.Width * bmp.Height;
        if (px > MaxPixels)
            throw TooLarge(item.Name, string.Format(CultureInfo.InvariantCulture, "{0}×{1} px", bmp.Width, bmp.Height),
                $"{MaxPixels / 1_000_000} megapixels");
    }

    public static string? ExactlyTwo(IReadOnlyList<InputItem> items) =>
        items.Count == 2 ? null : $"needs exactly 2 files ({items.Count} given)";

    static string Stem(JobContext c) => $"{c.Items[0].Stem} vs {c.Items[1].Stem}";

    public static async Task Images(JobContext c, CancellationToken ct)
    {
        if (ExactlyTwo(c.Items) is { } why) throw new ToolException("Compare " + why + ".");
        using var a = await ImageOps.LoadAsync(c, c.Items[0], ct).ConfigureAwait(false);
        CheckPixels(c.Items[0], a);
        c.Progress.Report(0.25);
        using var b = await ImageOps.LoadAsync(c, c.Items[1], ct).ConfigureAwait(false);
        CheckPixels(c.Items[1], b);
        c.Progress.Report(0.5);
        var (r, diff) = ImageDiff.Compare(a, b, Math.Clamp(c.Int("tolerance", 16), 0, 255), ct);
        using (diff)
        {
            var inv = CultureInfo.InvariantCulture;
            int tolerance = Math.Clamp(c.Int("tolerance", 16), 0, 255);
            string summary = r.Identical ? "Identical"
                : r.Differing == 0
                    ? (r.SizeA == r.SizeB ? $"No differences above tolerance {tolerance}" : "Same pixels where they overlap")
                      + (r.Slight > 0 ? string.Format(inv, " ({0:N0} pixels differ slightly)", r.Slight) : "")
                : string.Format(inv, "{0} of pixels differ ({1:N0}), changes within {2}×{3} at ({4}, {5})",
                    r.PercentText, r.Differing, r.Box!.Value.Width, r.Box.Value.Height, r.Box.Value.X, r.Box.Value.Y);
            if (r.SizeA != r.SizeB)
                summary += string.Format(inv, "; sizes differ: {0}×{1} vs {2}×{3} (compared the overlapping {4}×{5})",
                    r.SizeA.Width, r.SizeA.Height, r.SizeB.Width, r.SizeB.Height, diff.Width, diff.Height);
            c.ClipboardText = $"{c.Items[0].Name} vs {c.Items[1].Name}: {summary}";
            c.Message = summary;
            if (r.NoVisibleChange) { c.Skip(summary); c.Message = summary; return; }
            using var sheet = ImageDiff.Sheet(a, diff, b, r.Box, c.Items[0].Name, $"Difference · {r.PercentText}", c.Items[1].Name);
            c.Progress.Report(0.8);
            var o = c.NewOutputIn(c.Items[0].Dir, Stem(c), ".png");
            ImageOps.Save(sheet, o.TempPath, "png", 0);
        }
    }

    public static async Task Texts(JobContext c, CancellationToken ct)
    {
        if (ExactlyTwo(c.Items) is { } why) throw new ToolException("Compare " + why + ".");
        var a = await ReadText(c.Items[0], ct).ConfigureAwait(false);
        var b = await ReadText(c.Items[1], ct).ConfigureAwait(false);
        await Report(c, a, b, null, ct).ConfigureAwait(false);
    }

    /// <summary>Null when the files came from exactly two dropped folders, else why not.</summary>
    public static string? TwoFolders(IReadOnlyList<InputItem> items)
    {
        if (items.Any(i => i.Root == null)) return "needs exactly 2 folders";
        int n = items.Select(i => i.Root!).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        return n == 2 ? null : $"needs exactly 2 folders ({n} given)";
    }

    /// <summary>Most changed text files whose line changes are included in a folder report.</summary>
    public const int MaxFolderTextDiffs = 100;

    public static async Task Folders(JobContext c, CancellationToken ct)
    {
        if (TwoFolders(c.Items) is { } why) throw new ToolException("Compare " + why + ".");
        var roots = c.Items.Select(i => i.Root!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        bool content = c.Bool("content");
        var r = await FolderDiff.CompareAsync(roots[0], roots[1], content, c.Progress, ct).ConfigureAwait(false);
        string nameA = FolderDiff.DisplayName(roots[0]), nameB = FolderDiff.DisplayName(roots[1]);
        var inv = CultureInfo.InvariantCulture;
        if (r.Identical)
        {
            var same = string.Format(inv, "No differences ({0:N0} files)", r.Entries.Count);
            c.ClipboardText = $"{nameA} vs {nameB}: {same}";
            c.Skip(same);
            c.Message = same;
            return;
        }
        c.Message = string.Format(inv, "{0:N0} changed, {1:N0} only in {2}, {3:N0} only in {4}",
            r.Count(FolderDiff.Change.Changed), r.Count(FolderDiff.Change.OnlyA), nameA, r.Count(FolderDiff.Change.OnlyB), nameB);
        c.ClipboardText = $"{nameA} vs {nameB}: {c.Message}";

        var diffs = new List<(string, string, TextDiff.Summary)>();
        foreach (var e in r.Entries.Where(e => e.Change == FolderDiff.Change.Changed))
        {
            if (diffs.Count >= MaxFolderTextDiffs) break;
            ct.ThrowIfCancellationRequested();
            var ta = FolderDiff.SmallText(Path.Combine(roots[0], e.Path));
            var tb = ta == null ? null : FolderDiff.SmallText(Path.Combine(roots[1], e.Path));
            if (ta == null || tb == null) continue;
            var la = TextDiff.SplitLines(ta); var lb = TextDiff.SplitLines(tb);
            var edits = TextDiff.Lines(la, lb, ct: ct);
            var s = TextDiff.Summarize(edits);
            if (s.Identical) continue; // only line endings or encoding differ
            diffs.Add((e.Path, TextDiff.Unified(la, lb, edits, "a/" + e.Path, "b/" + e.Path), s));
        }
        c.Progress.Report(0.95);
        var o = c.NewOutputIn(Path.GetDirectoryName(roots[0].TrimEnd('\\', '/')) ?? roots[0], $"{nameA} vs {nameB}", ".html");
        await File.WriteAllTextAsync(o.TempPath, FolderDiff.Html(r, diffs, content), Utf8NoBom, ct).ConfigureAwait(false);
    }

    /// <summary>Documents, spreadsheets, slides and PDFs (or a mix with a text file): extracts text with LibreOffice, then compares.</summary>
    public static async Task Documents(JobContext c, CancellationToken ct)
    {
        if (ExactlyTwo(c.Items) is { } why) throw new ToolException("Compare " + why + ".");
        var texts = new string[2];
        for (int i = 0; i < 2; i++)
        {
            var item = c.Items[i];
            int index = i;
            var p = new SyncProgress<double>(v => c.Progress.Report(Math.Min(0.9, (index + v) * 0.45)));
            texts[i] = item.Kind == FileKind.Text
                ? await ReadText(item, ct).ConfigureAwait(false)
                : await DocumentText(c, item, p, ct).ConfigureAwait(false);
        }
        var formats = c.Items.Where(i => i.Kind == FileKind.Document).Select(i => i.Format).ToHashSet();
        var notes = new List<string>();
        if (formats.Contains("word")) notes.Add("Documents: text only; formatting, images and layout aren't compared.");
        if (formats.Contains("sheet")) notes.Add("Spreadsheets: every sheet's cell values as shown, one line per row; formulas, formatting and charts aren't compared.");
        if (formats.Contains("slides")) notes.Add("Slides: the text on each slide; speaker notes, images and layout aren't compared.");
        if (formats.Contains("pdf")) notes.Add("PDFs: the text on each page in reading order; scanned pages (pictures of text) have none.");
        await Report(c, texts[0], texts[1], string.Join(" ", notes), ct).ConfigureAwait(false);
    }

    /// <summary>A document's text through LibreOffice: Writer text directly, the others from flat XML.</summary>
    static async Task<string> DocumentText(JobContext c, InputItem item, IProgress<double> progress, CancellationToken ct)
    {
        var target = item.Format switch
        {
            "sheet" => OfficeTarget.Fods,
            "slides" => OfficeTarget.Fodp,
            "pdf" => OfficeTarget.Fodg,
            _ => OfficeTarget.Txt,
        };
        var tmp = ImageOps.TempFile(target.Ext);
        try
        {
            await Office.ConvertAsync(c.OfficeExe, item.Path, target, tmp, progress, ct).ConfigureAwait(false);
            if (target == OfficeTarget.Txt)
            {
                if (new FileInfo(tmp).Length > MaxTextBytes) throw TooLarge(item.Name, "text over " + TextLimit, TextLimit);
                return TextOps.Decode(await File.ReadAllBytesAsync(tmp, ct).ConfigureAwait(false)).Text;
            }
            using var reader = new StreamReader(tmp, Encoding.UTF8);
            try
            {
                return target == OfficeTarget.Fods ? OfficeText.Spreadsheet(reader, MaxTextBytes / 2)
                    : OfficeText.Drawing(reader, target == OfficeTarget.Fodp ? "Slide" : "Page", MaxTextBytes / 2);
            }
            catch (OfficeText.TooLargeException) { throw TooLarge(item.Name, "text over " + TextLimit, TextLimit); }
            catch (System.Xml.XmlException ex) { throw new ToolException($"Couldn't read the text LibreOffice extracted from {item.Name}: {ex.Message}"); }
        }
        finally { ImageOps.TryDelete(tmp); }
    }

    static async Task Report(JobContext c, string textA, string textB, string? note, CancellationToken ct)
    {
        var la = TextDiff.SplitLines(textA);
        var lb = TextDiff.SplitLines(textB);
        for (int i = 0; i < 2; i++)
        {
            int n = i == 0 ? la.Length : lb.Length;
            if (n > MaxLines) throw TooLarge(c.Items[i].Name, FormattableString.Invariant($"{n:N0} lines"), FormattableString.Invariant($"{MaxLines:N0} lines"));
        }
        bool ignore = c.Bool("ignorespace");
        var edits = TextDiff.Lines(la, lb, ignoreSpace: ignore, ignoreCase: false, ct);
        var s = TextDiff.Summarize(edits);
        string nameA = c.Items[0].Name, nameB = c.Items[1].Name;
        if (s.Identical)
        {
            c.ClipboardText = $"{nameA} vs {nameB}: no differences";
            c.Skip("No differences");
            return;
        }
        c.Message = string.Format(CultureInfo.InvariantCulture, "+{0} −{1} lines", s.Added, s.Removed);
        c.ClipboardText = $"{nameA} vs {nameB}: {c.Message}";
        c.Progress.Report(0.95);
        if (c.Str("format") == "diff")
        {
            var o = c.NewOutputIn(c.Items[0].Dir, Stem(c), ".diff");
            await File.WriteAllTextAsync(o.TempPath, TextDiff.Unified(la, lb, edits, nameA, nameB), Utf8NoBom, ct).ConfigureAwait(false);
        }
        else
        {
            var o = c.NewOutputIn(c.Items[0].Dir, Stem(c), ".html");
            await File.WriteAllTextAsync(o.TempPath, TextDiff.Html(la, lb, edits, nameA, nameB, note), Utf8NoBom, ct).ConfigureAwait(false);
        }
    }
}
