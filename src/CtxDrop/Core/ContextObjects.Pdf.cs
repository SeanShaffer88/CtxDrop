using System.Text.RegularExpressions;

namespace CtxDrop.Core;

/// <summary>
/// PDF extractor: Poppler's pdftotext (an optional tool CtxDrop locates) writes the text layer, one page per form
/// feed; each page becomes paragraphs cited by page number. Lines that repeat at the top or bottom of most pages
/// (running headers, footers, page numbers) are removed. Pages with no text layer are named in the notes.
/// </summary>
public static partial class ContextObjects
{
    static readonly Regex Digits = new(@"\d+", RegexOptions.CultureInvariant);

    static async Task PdfAsync(string path, Settings settings, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        var exe = ToolResolver.Resolve(Capability.Poppler, settings)
            ?? throw new ToolException("To read a PDF, CtxDrop needs Poppler (pdftotext). Poppler is not on this computer. Run 'CtxDrop.exe deps' for details.");
        var dir = Path.Combine(Path.GetTempPath(), "CtxDrop");
        Directory.CreateDirectory(dir);
        var txt = Path.Combine(dir, "context-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            var result = await ProcessRunner.RunAsync(exe, ["-enc", "UTF-8", "-eol", "unix", path, txt], null, null,
                TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
            if (result.ExitCode != 0 || !File.Exists(txt))
            {
                var tail = result.StderrTail.Count > 0 ? string.Join(" ", result.StderrTail.TakeLast(3)) : "no details";
                throw new ToolException($"Poppler cannot read this PDF (exit {result.ExitCode}): {tail}");
            }
            var text = TextOps.Decode(await TextOps.ReadFileAsync(txt, ct).ConfigureAwait(false)).Text;
            var empty = PdfPages(text, chunks, notes);
            if (empty.Count > 0) await OcrPdfPagesAsync(path, empty, settings, chunks, notes, ct).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(txt); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Splits pdftotext output (pages end with a form feed) into cited paragraphs.</summary>
    internal static List<int> PdfPages(string text, List<ContextChunk> chunks, List<string> notes)
    {
        var pages = text.Replace("\r\n", "\n").Split('\f').ToList();
        if (pages.Count > 1 && pages[^1].Trim().Length == 0) pages.RemoveAt(pages.Count - 1);
        var lines = pages.Select(p => p.Split('\n').ToList()).ToList();

        // A first or last line that comes back (digits ignored) on at least half the pages, and on 3 or more, is a running header or footer.
        static string Key(string l) => Digits.Replace(l.Trim(), "#");
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var page in lines)
        {
            var edge = Edges(page).Select(i => Key(page[i])).Distinct();
            foreach (var k in edge) counts[k] = counts.GetValueOrDefault(k) + 1;
        }
        var repeated = counts.Where(kv => kv.Value >= 3 && kv.Value * 2 >= lines.Count).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
        int removed = 0;
        foreach (var page in lines)
            foreach (var i in Edges(page).OrderDescending())
                if (repeated.Contains(Key(page[i]))) { page[i] = ""; removed++; }
        if (removed > 0) notes.Add($"Removed {removed} repeated header or footer lines.");
        var empty = new List<int>();

        for (int p = 0; p < lines.Count; p++)
        {
            int before = chunks.Count;
            var block = new List<string>();
            // pdftotext gives either one line per paragraph or one line per printed line, often with no blank line
            // between paragraphs. A paragraph ends at a blank line, after a short line (a heading or the last line of a
            // paragraph) or after a line that ends a sentence.
            int widest = lines[p].Select(l => l.Trim().Length).DefaultIfEmpty(0).Max();
            void Close()
            {
                if (block.Count == 0) return;
                chunks.Add(new ContextChunk("paragraph", string.Join(" ", block), new ChunkLocation(Page: p + 1)));
                block.Clear();
            }
            foreach (var line in lines[p])
            {
                var t = line.Trim();
                if (t.Length == 0) { Close(); continue; }
                block.Add(t);
                if (t.Length < widest * 0.6 || t[^1] is '.' or '!' or '?' or ':') Close();
            }
            Close();
            if (chunks.Count == before) empty.Add(p + 1);
            if (chunks.Count > MaxChunks) return empty;
        }
        if (empty.Count > 0) notes.Add(NoTextLayerNote(empty));
        return empty;
    }

    internal static string NoTextLayerNote(List<int> pages) =>
        (pages.Count == 1 ? $"Page {pages[0]} has" : $"Pages {Ranges(pages)} have")
        + " no text layer. To read these pages with OCR, CtxDrop needs Tesseract. Tesseract is not on this computer.";

    /// <summary>The index of the first and the last non-empty line of a page.</summary>
    static IEnumerable<int> Edges(List<string> page)
    {
        int first = page.FindIndex(l => l.Trim().Length > 0);
        if (first < 0) yield break;
        yield return first;
        int last = page.FindLastIndex(l => l.Trim().Length > 0);
        if (last != first) yield return last;
    }

    /// <summary>[1,2,3,5] → "1–3, 5".</summary>
    static string Ranges(List<int> n)
    {
        var parts = new List<string>();
        for (int i = 0; i < n.Count;)
        {
            int j = i;
            while (j + 1 < n.Count && n[j + 1] == n[j] + 1) j++;
            parts.Add(i == j ? $"{n[i]}" : $"{n[i]}–{n[j]}");
            i = j + 1;
        }
        return string.Join(", ", parts);
    }
}
