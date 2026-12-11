using UglyToad.PdfPig;
using UglyToad.PdfPig.AcroForms;
using UglyToad.PdfPig.AcroForms.Fields;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using UglyToad.PdfPig.Exceptions;
using UglyToad.PdfPig.Core;

namespace CtxDrop.Core;

public static partial class ContextObjects
{
    static List<int> PdfLayout(string path, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        if (new FileInfo(path).Length > MaxXmlBytes) throw new ToolException("The PDF exceeds the 64 MB context limit.");
        try
        {
            using var document = PdfDocument.Open(path);
            if (document.IsEncrypted) throw new ToolException("This PDF is protected. Save an unlocked copy before extraction.");
            if (document.NumberOfPages > 500) throw new ToolException("The PDF exceeds the 500 page context limit.");
            var empty = new List<int>();
            for (int p = 1; p <= document.NumberOfPages && chunks.Count <= MaxChunks; p++)
            {
                ct.ThrowIfCancellationRequested();
                var page = document.GetPage(p);
                if (page.Letters.Count > 100_000) throw new ToolException("A PDF page exceeds the context glyph limit.");
                var words = page.GetWords(NearestNeighbourWordExtractor.Instance).OrderByDescending(w => w.BoundingBox.Bottom).ThenBy(w => w.BoundingBox.Left).ToArray();
                if (words.Length == 0) { empty.Add(p); continue; }
                // Baseline buckets and large horizontal gaps are a conservative layout heuristic, not semantic table recognition.
                var lines = words.GroupBy(w => Math.Round(w.BoundingBox.Bottom / 3)).OrderByDescending(g => g.Key);
                foreach (var line in lines)
                {
                    var ordered = line.OrderBy(w => w.BoundingBox.Left).ToArray();
                    var cells = new List<string>();
                    var cell = new List<string>();
                    double right = double.MinValue;
                    foreach (var word in ordered)
                    {
                        if (cell.Count > 0 && word.BoundingBox.Left - right > Math.Max(12, word.BoundingBox.Height * 1.5))
                        { cells.Add(string.Join(' ', cell)); cell.Clear(); }
                        cell.Add(word.Text); right = word.BoundingBox.Right;
                    }
                    if (cell.Count > 0) cells.Add(string.Join(' ', cell));
                    chunks.Add(new(cells.Count > 1 ? "table" : "paragraph", string.Join(" | ", cells), new(Page: p)));
                    if (chunks.Count > MaxChunks) break;
                }
            }
            RemoveLayoutHeaders(chunks, document.NumberOfPages, notes);
            if (empty.Count > 0) notes.Add(NoTextLayerNote(empty));
            if (document.TryGetForm(out var form))
            {
                // Explicit iterative traversal prevents unbounded caller recursion in malformed field trees.
                var stack = new Stack<(AcroFieldBase Field, int Depth)>(form.Fields.Reverse().Select(f => (f, 0)));
                int seen = 0;
                while (stack.TryPop(out var node))
                {
                    ct.ThrowIfCancellationRequested();
                    if (++seen > 5000 || node.Depth > 32) throw new ToolException("The PDF form exceeds the context field limit.");
                    if (node.Field is AcroNonTerminalField parent)
                    {
                        foreach (var child in parent.Children.Reverse()) stack.Push((child, node.Depth + 1));
                        continue;
                    }
                    var pair = node.Field.GetFieldValue();
                    chunks.Add(new("form", (pair.Key ?? "Unnamed field") + ": " + (pair.Value ?? ""), new(Page: node.Field.PageNumber)));
                }
            }
            foreach (var annotation in PdfAnnotations.Read(path, ct))
                chunks.Add(new("comment", string.Join("\n", new[] { annotation.Comment, annotation.MarkedText }.Where(s => s is not null)), new(Page: annotation.Page)));
            notes.Add("PDF table rows use baseline and horizontal-gap heuristics. Verify column boundaries against the page. Form fields include literal values only.");
            return empty;
        }
        catch (Exception ex) when (ex is PdfDocumentFormatException or PdfDocumentEncryptedException or InvalidOperationException or ArgumentException)
        { throw new ToolException("CtxDrop cannot read the PDF layout or form fields. The source was not changed."); }
    }

    internal static void RemoveLayoutHeaders(List<ContextChunk> chunks, int pages, List<string> notes)
    {
        var edges = chunks.Where(c => c.Type == "paragraph" && c.Loc.Page is not null).GroupBy(c => c.Loc.Page)
            .SelectMany(page => new[] { page.First(), page.Last() }.Distinct()).ToArray();
        var repeated = edges.GroupBy(c => Digits.Replace(c.Text.Trim(), "#"), StringComparer.Ordinal)
            .Where(g => g.Select(c => c.Loc.Page).Distinct().Count() >= 3 && g.Select(c => c.Loc.Page).Distinct().Count() * 2 >= pages)
            .Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var remove = edges.Where(c => repeated.Contains(Digits.Replace(c.Text.Trim(), "#"))).ToHashSet();
        int removed = chunks.RemoveAll(remove.Contains);
        if (removed > 0) notes.Add($"Removed {removed} repeated header or footer lines.");
    }
}
