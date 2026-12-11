using UglyToad.PdfPig;
using UglyToad.PdfPig.Annotations;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using UglyToad.PdfPig.Exceptions;

namespace CtxDrop.Core;

/// <summary>Reads PDF review notes without running document actions or changing the source.</summary>
internal static class PdfAnnotations
{
    internal sealed record Entry(int Page, string Type, string? Comment, string? MarkedText, string? TextStatus);

    internal static List<Entry> Read(string path, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            using var input = File.OpenRead(path);
            if (input.Length > 64L * 1024 * 1024)
                throw new ToolException("This PDF is larger than the 64 MB review export limit.");
            using var document = PdfDocument.Open(input);
            if (document.IsEncrypted)
                throw new ToolException("This PDF is protected. Save an unlocked copy before you export review notes.");
            if (document.NumberOfPages > 500)
                throw new ToolException("This PDF has more than 500 pages. Export review notes from a smaller PDF.");

            var notes = new List<Entry>();
            long selectionBudget = 20_000_000;
            long characters = 0;
            for (var number = 1; number <= document.NumberOfPages; number++)
            {
                ct.ThrowIfCancellationRequested();
                var page = document.GetPage(number);
                IReadOnlyList<Word>? words = null;
                foreach (var annotation in page.GetAnnotations())
                {
                    ct.ThrowIfCancellationRequested();
                    var kind = annotation.Type switch
                    {
                        AnnotationType.Text => "comment",
                        AnnotationType.FreeText => "text",
                        AnnotationType.Highlight => "highlight",
                        AnnotationType.Underline => "underline",
                        AnnotationType.StrikeOut => "strikeout",
                        AnnotationType.Squiggly => "squiggly",
                        _ => null, // Includes Popup, Link, Widget and FileAttachment.
                    };
                    if (kind is null) continue;

                    var comment = string.IsNullOrWhiteSpace(annotation.Content) ? null : annotation.Content;
                    var marksText = kind is not ("comment" or "text");
                    if (!marksText && comment is null) continue;

                    string? marked = null;
                    if (marksText && annotation.QuadPoints.Count > 0 && page.Letters.Count > 0)
                    {
                        selectionBudget -= (long)annotation.QuadPoints.Count * page.Letters.Count;
                        if (selectionBudget < 0 || annotation.QuadPoints.Count > 2048)
                            throw new ToolException("This PDF has too much marked text for one review export.");
                        // PdfPig already transforms both glyphs and annotation points to the page coordinate system.
                        // Never substitute the enclosing rectangle: adjacent columns may be inside it.
                        var quads = annotation.QuadPoints.Select(q => Normalize(q.Points)).OfType<PdfPoint[]>().ToArray();
                        if (quads.Length > 0)
                        {
                            words ??= page.GetWords(NearestNeighbourWordExtractor.Instance).ToArray();
                            marked = ReadSelection(words, quads, ct);
                        }
                    }

                    characters += (comment?.Length ?? 0) + (marked?.Length ?? 0);
                    if (notes.Count >= 5000 || characters > 2_000_000)
                        throw new ToolException("This PDF has too many review notes for one export.");
                    notes.Add(new(number, kind, comment, marked, marksText ? marked is null ? "unavailable" : "available" : null));
                }
            }
            return notes;
        }
        catch (PdfDocumentEncryptedException)
        {
            throw new ToolException("This PDF is protected. Save an unlocked copy before you export review notes.");
        }
        catch (Exception ex) when (ex is PdfDocumentFormatException or IOException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // Raw parser messages can contain text from the document. Do not put it in logs.
            throw new ToolException("CtxDrop cannot read review notes from this PDF. The source was not changed.");
        }
    }

    static string? ReadSelection(IReadOnlyList<Word> words, PdfPoint[][] quads, CancellationToken ct)
    {
        var pieces = new List<string>();
        foreach (var word in words)
        {
            ct.ThrowIfCancellationRequested();
            var selected = string.Concat(word.Letters.Where(letter =>
                quads.Any(quad => Contains(quad, letter.BoundingBox.Centroid))).Select(letter => letter.Value)).Trim();
            if (selected.Length != 0) pieces.Add(selected);
        }
        return pieces.Count == 0 ? null : string.Join(' ', pieces);
    }

    // PDF-spec and Acrobat order differ. Order the same four points around their center.
    static PdfPoint[]? Normalize(ReadOnlySpan<PdfPoint> points)
    {
        var quad = points.ToArray();
        if (quad.Length != 4 || quad.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y)) || quad.Distinct().Count() != 4)
            return null;
        var center = new PdfPoint(quad.Average(p => p.X), quad.Average(p => p.Y));
        var sorted = quad.OrderBy(p => Math.Atan2(p.Y - center.Y, p.X - center.X)).ToArray();
        return Enumerable.Range(0, 4).All(i => Cross(sorted[i], sorted[(i + 1) % 4], center) > 0.0001) ? sorted : null;
    }

    static bool Contains(PdfPoint[] quad, PdfPoint point)
    {
        for (var i = 0; i < quad.Length; i++)
            if (Cross(quad[i], quad[(i + 1) % quad.Length], point) < -0.0001) return false;
        return true;
    }

    static double Cross(PdfPoint a, PdfPoint b, PdfPoint p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
}
