using System.ComponentModel;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    // ── Documents ────────────────────────────────────────────────────────────────

    public static Task OfficeConvert(JobContext c, CancellationToken ct, OfficeTarget target)
    {
        var o = c.NewOutput(target.Ext, "_converted");
        return Office.ConvertAsync(c.OfficeExe, c.Item.Path, target, o.TempPath, c.Progress, ct);
    }

    /// Sends this job's one file to the default printer, once per copy, through the
    /// shell print verb. Print runs per file: a bulk drop is one job per file in drop
    /// order, so a file that cannot print fails its own job with the plain reason and
    /// the rest still print. The run makes no output file — nothing to verify, commit
    /// or undo — so the message is the record, like the clipboard actions.
    /// </summary>
    public static Task Print(JobContext c, CancellationToken ct)
    {
        var plan = PrintPlan.Build([c.Item], c.Int("copies", 1));
        for (int n = 0; n < plan.Count; n++)
        {
            ct.ThrowIfCancellationRequested();
            try { PlatformServices.Current.PrintFile(plan[n].Item.Path); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1155) // no program is associated with the file type
            {
                throw new ToolException($"No program is set to print '{c.Item.Name}'.");
            }
            catch (Exception ex)
            {
                throw new ToolException($"CtxDrop cannot print '{c.Item.Name}': {ex.Message}");
            }
            c.Progress.Report((double)(n + 1) / plan.Count);
        }
        c.Message = plan.Count == 1 ? "Sent to the default printer" : $"Sent to the default printer · {plan.Count} copies";
        return Task.CompletedTask;
    }

    /// <summary>
    /// Extracts a page range from a PDF with Ghostscript (locate-only, like every
    /// optional tool). Page numbers are 1-based; last = 0 keeps every page from the
    /// first page to the end of the document.
    /// </summary>
    public static async Task PdfPages(JobContext c, CancellationToken ct)
    {
        var exe = ToolResolver.Resolve(Capability.Ghostscript, c.Settings)
            ?? throw new ToolException("'Extract pages' needs Ghostscript, which is not on this computer. Run 'CtxDrop.exe deps' for details.");
        var first = Math.Max(1, c.Int("first", 1));
        var last = Math.Max(0, c.Int("last", 0));
        if (last > 0 && last < first)
            throw new ToolException($"The last page ({last}) is before the first page ({first}).");
        var o = c.NewSuffixed("_pages", ".pdf");
        var argv = new List<string>
        {
            "-sDEVICE=pdfwrite", "-dCompatibilityLevel=1.5", "-dNOPAUSE", "-dQUIET", "-dBATCH",
            $"-dFirstPage={first}",
        };
        if (last > 0) argv.Add($"-dLastPage={last}");
        argv.Add($"-sOutputFile={o.TempPath}");
        argv.Add(c.Item.Path);
        var result = await ProcessRunner.RunAsync(exe, argv, null, null, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0 || !File.Exists(o.TempPath) || new FileInfo(o.TempPath).Length == 0)
        {
            var tail = result.StderrTail.Count > 0 ? string.Join(" ", result.StderrTail.TakeLast(3)) : "no details";
            throw new ToolException($"Ghostscript cannot extract those pages (exit {result.ExitCode}): {tail}");
        }
    }

    /// <summary>
    /// Joins two or more PDFs into one, in the order they were dropped, with Poppler's
    /// pdfunite (a sibling of pdftotext). Poppler is locate-only, like every optional tool.
    /// </summary>
    public static async Task MergePdfs(JobContext c, CancellationToken ct)
    {
        var exe = ToolResolver.ResolveSibling(Capability.Poppler, c.Settings, "pdfunite.exe")
            ?? throw new ToolException("'Merge PDFs' needs Poppler (pdfunite), which is not on this computer. Run 'CtxDrop.exe deps' for details.");
        var o = c.NewOutput(".pdf", "_merged");
        var argv = new List<string>();
        foreach (var item in c.Items) argv.Add(item.Path);
        argv.Add(o.TempPath);
        var result = await ProcessRunner.RunAsync(exe, argv, null, null, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0 || !File.Exists(o.TempPath) || new FileInfo(o.TempPath).Length == 0)
        {
            var tail = result.StderrTail.Count > 0 ? string.Join(" ", result.StderrTail.TakeLast(3)) : "no details";
            throw new ToolException($"Poppler cannot merge these PDFs (exit {result.ExitCode}): {tail}");
        }
    }

    // ── Ebooks ───────────────────────────────────────────────────────────────

    /// <summary>The plain reason a Calibre action gives when Calibre isn't on the machine.</summary>
    static string CalibreMissing(string title)
    {
        var dep = ToolCatalog.For(Capability.Calibre);
        return $"'{title}' needs {dep?.DisplayName ?? "Calibre"}, which is not on this computer. " +
               (dep?.WingetId is { } w ? $"Install it with: winget install {w} — or run 'CtxDrop.exe deps' for all tools." : "Run 'CtxDrop.exe deps' for details.");
    }

    /// <summary>ebook-convert is input-then-output; the output file's extension picks the format.</summary>
    internal static List<string> EbookConvertArgs(string input, string output) => [input, output];

    /// <summary>ebook-meta edits one file in place and takes only the values that were given.</summary>
    internal static List<string> EbookMetaArgs(string file, string title, string author)
    {
        var argv = new List<string> { file };
        if (title.Length > 0) { argv.Add("--title"); argv.Add(title); }
        if (author.Length > 0) { argv.Add("--authors"); argv.Add(author); }
        return argv;
    }

    /// <summary>
    /// Converts one ebook with Calibre's ebook-convert. The target format is a parameter,
    /// so this is a handler, not a descriptor row: a row reserves its output with one fixed
    /// extension before parameters are read, and the chosen format decides the extension.
    /// </summary>
    public static async Task ConvertEbook(JobContext c, CancellationToken ct)
    {
        var exe = ToolResolver.Resolve(Capability.Calibre, c.Settings)
            ?? throw new ToolException(CalibreMissing("Convert ebook"));
        var format = c.Str("bookformat");
        if (format is not ("epub" or "mobi" or "azw3" or "pdf" or "txt")) format = "epub";
        var o = c.NewOutput("." + format, "_converted");
        var result = await ProcessRunner.RunAsync(exe, EbookConvertArgs(c.Item.Path, o.TempPath), null, null, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0 || !File.Exists(o.TempPath) || new FileInfo(o.TempPath).Length == 0)
        {
            var tail = result.StderrTail.Count > 0 ? string.Join(" ", result.StderrTail.TakeLast(3)) : "no details";
            throw new ToolException($"Calibre cannot convert this book (exit {result.ExitCode}): {tail}");
        }
    }

    /// <summary>
    /// Writes the book's cover image beside the book. An EPUB is a zip, so the cover comes
    /// out with managed code alone (see <see cref="EpubCover"/>); no tool is needed. A book
    /// that names no cover skips with the reason.
    /// </summary>
    public static async Task ExtractEbookCover(JobContext c, CancellationToken ct)
    {
        try
        {
            using var zip = ZipFile.OpenRead(c.Item.Path);
            var cover = EpubCover.FindCover(zip);
            if (cover is null) { c.Skip("This book has no cover image."); return; }
            var entry = zip.Entries.First(e => string.Equals(e.FullName, cover.EntryPath, StringComparison.OrdinalIgnoreCase));
            var o = c.NewSuffixed("_cover", cover.Extension);
            long done = 0, total = Math.Max(1, entry.Length);
            await using var src = entry.Open();
            await using var dst = new FileStream(o.TempPath, FileMode.CreateNew, FileAccess.Write);
            await CopyAsync(src, dst, n => { done += n; c.Progress.Report(Math.Min(0.99, (double)done / total)); }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException)
        {
            throw new ToolException($"CtxDrop cannot read '{c.Item.Name}' as an EPUB book.");
        }
    }

    /// <summary>
    /// Sets the title and/or author with Calibre's ebook-meta. ebook-meta edits its file in
    /// place, so it runs on a copy the planner reserved — the input is never written, like
    /// every built-in handler. Neither value given: the run skips with the reason.
    /// </summary>
    public static async Task SetEbookMeta(JobContext c, CancellationToken ct)
    {
        var title = c.Str("title").Trim();
        var author = c.Str("author").Trim();
        if (title.Length == 0 && author.Length == 0) { c.Skip("Enter a title or an author."); return; }
        var exe = ToolResolver.ResolveSibling(Capability.Calibre, c.Settings, "ebook-meta.exe")
            ?? throw new ToolException(CalibreMissing("Set title and author"));
        var o = c.NewSuffixed("_meta", c.Item.Ext);
        File.Copy(c.Item.Path, o.TempPath);
        var result = await ProcessRunner.RunAsync(exe, EbookMetaArgs(o.TempPath, title, author), null, null, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0 || !File.Exists(o.TempPath) || new FileInfo(o.TempPath).Length == 0)
        {
            var tail = result.StderrTail.Count > 0 ? string.Join(" ", result.StderrTail.TakeLast(3)) : "no details";
            throw new ToolException($"Calibre cannot set the title and author (exit {result.ExitCode}): {tail}");
        }
    }

    /// <summary>Writes annotations as a separate file; the existing job runner commits the result.</summary>
    public static async Task ExportPdfAnnotations(JobContext c, CancellationToken ct)
    {
        var entries = PdfAnnotations.Read(c.Item.Path, ct);
        if (entries.Count == 0) { c.Skip("This PDF has no comments or highlights to export."); return; }
        var output = c.NewSuffixed("_annotations", ".json");
        await using var stream = new FileStream(output.TempPath, FileMode.CreateNew, FileAccess.Write);
        await System.Text.Json.JsonSerializer.SerializeAsync(stream,
            new { schema = "ctxdrop.pdf-annotations/1", annotations = entries },
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web) { WriteIndented = true }, ct).ConfigureAwait(false);
        c.Message = Fmt.Plural(entries.Count, "review note");
    }

    /// <summary>
    /// Reads the text in a PDF into one text file: Poppler's pdftoppm renders each
    /// page to an image and Tesseract reads each image, in page order. Two tools in
    /// sequence, so no descriptor row can drive it. The declared capability is Poppler
    /// (pre-flight resolves it); Tesseract is resolved here, and a missing one fails
    /// with the plain tool reason before any page is rendered. The rendered pages
    /// are scratch and are removed on every exit path.
    /// </summary>
    public static async Task OcrPdf(JobContext c, CancellationToken ct)
    {
        var pdftoppm = ToolResolver.ResolveSibling(Capability.Poppler, c.Settings, "pdftoppm.exe")
            ?? throw new ToolException("'OCR PDF' needs Poppler (pdftoppm), which is not on this computer. Run 'CtxDrop.exe deps' for details.");
        var tesseract = ToolResolver.Resolve(Capability.Tesseract, c.Settings)
            ?? throw new ToolException("'OCR PDF' needs Tesseract, which is not on this computer. Run 'CtxDrop.exe deps' for details.");
        var lang = c.Str("lang");
        if (lang.Length == 0) lang = "eng";

        var dir = Path.Combine(AppPaths.TempDir, "ocr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var render = await ProcessRunner.RunAsync(pdftoppm, PdfOcr.RenderArgs(c.Item.Path, Path.Combine(dir, "page")), null, null, null, ct).ConfigureAwait(false);
            var pages = PdfOcr.PageOrder(Directory.EnumerateFiles(dir, "page-*.png"));
            if (render.ExitCode != 0 || pages.Count == 0)
            {
                var tail = render.StderrTail.Count > 0 ? string.Join(" ", render.StderrTail.TakeLast(3)) : "no details";
                throw new ToolException($"Poppler cannot render this PDF (exit {render.ExitCode}): {tail}");
            }
            var texts = new List<string>();
            for (int i = 0; i < pages.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var stem = Path.Combine(dir, $"text{i}");
                var ocr = await ProcessRunner.RunAsync(tesseract, PdfOcr.OcrArgs(pages[i], stem, lang), null, null, null, ct).ConfigureAwait(false);
                var txt = stem + ".txt";
                if (ocr.ExitCode != 0 || !File.Exists(txt))
                {
                    var tail = ocr.StderrTail.Count > 0 ? string.Join(" ", ocr.StderrTail.TakeLast(3)) : "no details";
                    throw new ToolException($"Tesseract cannot read page {i + 1} (exit {ocr.ExitCode}): {tail}");
                }
                texts.Add(await File.ReadAllTextAsync(txt, ct).ConfigureAwait(false));
                c.Progress.Report(0.9 * (i + 1) / pages.Count);
            }
            var joined = PdfOcr.JoinPages(texts);
            if (joined.Length == 0) { c.Skip("No readable text found in this PDF."); return; }
            var o = c.NewOutput(".txt", "_ocr");
            await File.WriteAllTextAsync(o.TempPath, joined + "\n", Utf8NoBom, ct).ConfigureAwait(false);
            c.Message = Fmt.Plural(pages.Count, "page");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* temp cleanup is best-effort */ }
        }
    }
}
