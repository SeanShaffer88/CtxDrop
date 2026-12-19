namespace CtxDrop.Core;

internal enum PdfScanStatus { Unknown, TextLayer, Scanned }
internal enum PdfPageTextEvidence { Unknown, Present, Absent }

/// <summary>Facts captured after a complete page check; not a request to inspect or render a file.</summary>
internal readonly record struct PdfScanPage(PdfPageTextEvidence Text, bool PageSizedRaster);

/// <summary>Fail-closed interpretation of bounded PDF observations. No file I/O or tool invocation.</summary>
internal static class PdfScanEvidence
{
    internal const int MaxPages = 8;
    internal const int MaxSelection = 4;
    internal const int MaxInputBytes = 4 * 1024 * 1024;

    internal static PdfScanStatus Classify(long inputBytes, int pageCount, bool encrypted,
        bool inspectionComplete, IReadOnlyList<PdfScanPage> pages)
    {
        if (!inspectionComplete || encrypted || inputBytes is <= 0 or > MaxInputBytes
            || pageCount is <= 0 or > MaxPages || pages.Count != pageCount)
            return PdfScanStatus.Unknown;

        if (pages.All(page => page.Text == PdfPageTextEvidence.Present))
            return PdfScanStatus.TextLayer;

        return pages.All(page => page is { Text: PdfPageTextEvidence.Absent, PageSizedRaster: true })
            ? PdfScanStatus.Scanned : PdfScanStatus.Unknown;
    }

    /// <summary>
    /// Oversized, transformed or partial images are not proof of a scanned page. The caller must
    /// supply axis-aligned bounds already in the visible-page coordinate space and exclude masks.
    /// </summary>
    internal static bool IsPageSizedRaster(double pageWidth, double pageHeight,
        double left, double bottom, double right, double top, int pixelWidth, int pixelHeight)
    {
        if (!double.IsFinite(pageWidth) || !double.IsFinite(pageHeight) ||
            pageWidth <= 0 || pageHeight <= 0 || pixelWidth < 200 || pixelHeight < 200) return false;
        // Prove near-full coverage and reject implausible dimensions instead of accepting any
        // oversized transformed image. Such pages could be art, a thumbnail or a masked object.
        return left >= -.05 * pageWidth && left <= .05 * pageWidth &&
            right >= .95 * pageWidth && right <= 1.05 * pageWidth &&
            bottom >= -.05 * pageHeight && bottom <= .05 * pageHeight &&
            top >= .95 * pageHeight && top <= 1.05 * pageHeight;
    }

    /// <summary>
    /// The existing OCR leaf can be marked as recommended only once its normal target list and
    /// availability have been resolved. Missing snapshots and mixed selections never promote it.
    /// </summary>
    internal static bool ShouldRecommend(ActionMenuLeaf leaf, IReadOnlyList<InputItem> selection,
        IReadOnlyDictionary<string, PdfScanStatus> observations)
    {
        if (leaf.Action.Id != "doc.pdf.ocr" || !leaf.Enabled || selection.Count is <= 0 or > MaxSelection ||
            leaf.Targets.Count != selection.Count || observations.Count == 0) return false;

        return selection.All(item => item is { Readable: true, CloudOnly: false, Kind: FileKind.Document, Format: "pdf" }
            && observations.GetValueOrDefault(item.Path) == PdfScanStatus.Scanned
            && leaf.Targets.Any(target => PathIdentity.Comparer.Equals(target.Path, item.Path)));
    }
}
