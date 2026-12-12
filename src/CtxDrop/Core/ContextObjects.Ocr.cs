using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace CtxDrop.Core;

/// <summary>
/// The OCR tier: text read from pixels by Tesseract (an optional tool CtxDrop locates, never downloads). Images give a
/// details chunk (size and the safe photo details) and their text in paragraphs with pixel boxes; PDFs use OCR only
/// for the pages that have no text layer, rendered one by one with Poppler's pdftoppm. OCR chunks carry tier "ocr".
/// </summary>
public static partial class ContextObjects
{
    internal static readonly HashSet<string> OcrImageExts = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".tif", ".tiff", ".bmp", ".gif", ".webp" };

    const string OcrLanguage = "eng";
    const int MaxOcrPages = 100;
    static readonly TimeSpan OcrStall = TimeSpan.FromMinutes(2);

    // EXIF text tags that hold no location or device serial: description, make, model, artist, copyright, date taken.
    static readonly (int Tag, string Label)[] DetailTags =
        [(0x010F, "Camera make"), (0x0110, "Camera model"), (0x9003, "Taken"), (0x010E, "Description"), (0x013B, "Artist"), (0x8298, "Copyright")];

    static async Task ImageAsync(string path, Settings settings, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        if (ImageDetails(path, settings) is { Length: > 0 } details) chunks.Add(new ContextChunk("details", details, new ChunkLocation()));
        var tesseract = ToolResolver.Resolve(Capability.Tesseract, settings);
        if (tesseract is null)
        {
            notes.Add("To read the text in this image, CtxDrop needs Tesseract. Tesseract is not on this computer. Run 'CtxDrop.exe deps' for details.");
            return;
        }
        var lines = await TesseractTsvAsync(tesseract, path, ct).ConfigureAwait(false);
        var found = OcrParagraphs(lines, page: null, withBoxes: true);
        if (found.Count == 0) notes.Add("Tesseract found no text in this image.");
        chunks.AddRange(found);
    }

    /// <summary>"1920 × 1080 px" and the safe photo details, one per line; empty when nothing can be read.</summary>
#if CTXDROP_PORTABLE
    static string ImageDetails(string path, Settings settings) => PortableImages.Describe(path, settings);
#else
    static string ImageDetails(string path, Settings settings)
    {
        var lines = new List<string>();
        try
        {
            using var fs = File.OpenRead(path);
            using var img = System.Drawing.Image.FromStream(fs, useEmbeddedColorManagement: false, validateImageData: false);
            lines.Add($"{img.Width} × {img.Height} px");
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or IOException or ExternalException) { }   // WebP and others GDI+ cannot open
        try
        {
            var items = PhotoInfo.Read(path);
            foreach (var (tag, label) in DetailTags)
                if (items.FirstOrDefault(i => i.Id == tag && i.Type == 2 && i.Value is { Length: > 0 }) is { } item)
                {
                    var value = Encoding.UTF8.GetString(item.Value!).TrimEnd('\0').Trim();
                    if (value.Length > 0) lines.Add($"{label}: {value}");
                }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or ExternalException or InvalidOperationException) { }
        return string.Join("\n", lines);
    }

#endif
    /// <summary>Tesseract's TSV output (one word per row, with its box) for one image.</summary>
    static async Task<List<string>> TesseractTsvAsync(string tesseract, string image, CancellationToken ct)
    {
        var lines = new List<string>();
        var result = await ProcessRunner.RunAsync(tesseract, [image, "stdout", "-l", OcrLanguage, "tsv"],
            l => { lock (lines) lines.Add(l); }, null, OcrStall, ct,
            limits: new ProcessLimits(TimeSpan.FromMinutes(10), MaxOutputCharacters: 8 * 1024 * 1024, MaxLineCharacters: 64 * 1024)).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            var tail = result.StderrTail.Count > 0 ? string.Join(" ", result.StderrTail.TakeLast(3)) : "no details";
            throw new ToolException($"Tesseract cannot read {Path.GetFileName(image)} (exit {result.ExitCode}): {tail}");
        }
        return lines;
    }

    /// <summary>
    /// Groups Tesseract TSV words into paragraphs (its block and paragraph numbers), in reading order. Words on one
    /// line join with a space, and so do the lines of a paragraph. The box is the union of the word boxes.
    /// </summary>
    internal static List<ContextChunk> OcrParagraphs(IEnumerable<string> tsv, int? page, bool withBoxes)
    {
        var order = new List<(int Block, int Par)>();
        var words = new Dictionary<(int, int), List<(int Line, string Text, int X, int Y, int W, int H)>>();
        foreach (var row in tsv)
        {
            var f = row.Split('\t');
            if (f.Length < 12 || f[0] != "5") continue;   // level 5 = one word; the first row is the header
            var text = f[11].Trim();
            if (text.Length == 0) continue;
            static int N(string s) => int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : 0;
            var key = (N(f[2]), N(f[3]));
            if (!words.TryGetValue(key, out var list)) { words[key] = list = []; order.Add(key); }
            list.Add((N(f[4]), text, N(f[6]), N(f[7]), N(f[8]), N(f[9])));
        }
        var chunks = new List<ContextChunk>();
        foreach (var key in order)
        {
            var list = words[key];
            var text = string.Join(" ", list.Select(w => w.Text));
            int x = list.Min(w => w.X), y = list.Min(w => w.Y);
            int r = list.Max(w => w.X + w.W), b = list.Max(w => w.Y + w.H);
            var loc = new ChunkLocation(Page: page, Box: withBoxes ? new PixelBox(x, y, r - x, b - y) : null);
            chunks.Add(new ContextChunk("paragraph", text, loc, Tier: "ocr"));
        }
        return chunks;
    }

    /// <summary>OCR for the PDF pages with no text layer, when Poppler's pdftoppm and Tesseract are both here.</summary>
    static async Task OcrPdfPagesAsync(string path, List<int> empty, Settings settings, List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        var tesseract = ToolResolver.Resolve(Capability.Tesseract, settings);
        var pdftoppm = ToolResolver.ResolveSibling(Capability.Poppler, settings, "pdftoppm.exe");
        if (tesseract is null || pdftoppm is null)
        {
            notes.Add(MissingOcrToolsNote(tesseract is null, pdftoppm is null));
            return;
        }
        await OcrPdfPagesAsync(path, empty, tesseract, pdftoppm, chunks, notes, ct).ConfigureAwait(false);
    }

    internal static string MissingOcrToolsNote(bool noTesseract, bool noPdftoppm) =>
        (noTesseract, noPdftoppm) switch
        {
            (true, true) => "To read these pages with OCR, CtxDrop needs Tesseract and Poppler's pdftoppm. They are not on this computer.",
            (true, _) => "To read these pages with OCR, CtxDrop needs Tesseract. Tesseract is not on this computer.",
            _ => "To read these pages with OCR, CtxDrop needs Poppler's pdftoppm. It is not on this computer.",
        } + " Run 'CtxDrop.exe deps' for details.";

    internal static async Task OcrPdfPagesAsync(string path, List<int> empty, string tesseract, string pdftoppm,
        List<ContextChunk> chunks, List<string> notes, CancellationToken ct)
    {
        notes.Remove(NoTextLayerNote(empty));

        var pages = empty.Take(MaxOcrPages).ToList();
        var dir = Path.Combine(AppPaths.TempDir, "context-ocr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var found = new List<ContextChunk>();
        var blank = new List<int>();
        try
        {
            foreach (var page in pages)
            {
                ct.ThrowIfCancellationRequested();
                var prefix = Path.Combine(dir, $"p{page}");
                var n = page.ToString(CultureInfo.InvariantCulture);
                var render = await ProcessRunner.RunAsync(pdftoppm,
                    ["-png", "-r", PdfOcr.RenderDpi.ToString(CultureInfo.InvariantCulture), "-f", n, "-l", n, "-singlefile", path, prefix],
                    null, null, OcrStall, ct).ConfigureAwait(false);
                var png = prefix + ".png";
                if (render.ExitCode != 0 || !File.Exists(png))
                    throw new ToolException($"Poppler cannot render page {page} of this PDF (exit {render.ExitCode}).");
                var text = OcrParagraphs(await TesseractTsvAsync(tesseract, png, ct).ConfigureAwait(false), page, withBoxes: false);
                if (text.Count == 0) blank.Add(page);
                found.AddRange(text);
                File.Delete(png);
            }
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // Put the OCR text in page order among the text-layer chunks (OrderBy is stable).
        var merged = chunks.Concat(found).OrderBy(c => c.Loc.Page ?? 0).ToList();
        chunks.Clear();
        chunks.AddRange(merged);
        var read = pages.Except(blank).ToList();
        if (read.Count > 0) notes.Add(read.Count == 1 ? $"Page {read[0]} has no text layer, so Tesseract read it (tier \"ocr\")." : $"Pages {Ranges(read)} have no text layer, so Tesseract read them (tier \"ocr\").");
        if (blank.Count > 0) notes.Add((blank.Count == 1 ? $"On page {blank[0]}" : $"On pages {Ranges(blank)}") + ", Tesseract found no text.");
        if (empty.Count > pages.Count) notes.Add($"Only the first {MaxOcrPages} pages with no text layer were read with OCR.");
    }
}
