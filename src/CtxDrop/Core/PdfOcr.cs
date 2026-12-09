namespace CtxDrop.Core;

/// <summary>
/// The plan behind <c>doc.pdf.ocr</c>: the pdftoppm render arguments, the Tesseract
/// arguments for one page, the reading order of the rendered page images, and how the
/// per-page texts join into one file. Pure — no disk, no processes — so the shapes are
/// unit-testable; the handler only runs the tools and moves the files.
/// </summary>
public static class PdfOcr
{
    /// <summary>Render resolution. 300 dpi is the level Tesseract reads reliably;
    /// the PDF-to-images action's print choice is the house precedent.</summary>
    public const int RenderDpi = 300;

    /// <summary>pdftoppm renders every page of <paramref name="input"/> as a PNG named
    /// <paramref name="prefix"/>-1.png, -2.png, … beside the prefix.</summary>
    public static List<string> RenderArgs(string input, string prefix) =>
        ["-png", "-r", RenderDpi.ToString(CultureInfo.InvariantCulture), input, prefix];

    /// <summary>Tesseract reads one page image and writes <paramref name="outStem"/> + ".txt".</summary>
    public static List<string> OcrArgs(string image, string outStem, string lang) =>
        [image, outStem, "-l", lang];

    /// <summary>
    /// Page images in reading order. pdftoppm pads the page number to the width of the
    /// last page's number, but the order never relies on the padding: names sort by the
    /// number after the last dash, then by name.
    /// </summary>
    public static List<string> PageOrder(IEnumerable<string> paths) =>
        paths.OrderBy(p => PageNumber(p)).ThenBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();

    static int PageNumber(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        var dash = stem.LastIndexOf('-');
        return dash >= 0 && int.TryParse(stem[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue;
    }

    /// <summary>One text from the page texts: each page trimmed, empty pages left out,
    /// a blank line between pages.</summary>
    public static string JoinPages(IEnumerable<string> pageTexts) =>
        string.Join("\n\n", pageTexts.Select(t => t.Trim()).Where(t => t.Length > 0));
}
