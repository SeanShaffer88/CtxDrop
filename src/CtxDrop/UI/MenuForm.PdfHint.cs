namespace CtxDrop.UI;

internal sealed partial class MenuForm
{
    // Read the narrow evidence after showing the menu. This does not rebuild it, move
    // focus, choose an action or start OCR. The existing keyboard shortcuts are unchanged.
    async void ShowPdfScanHint()
    {
        if (_items.Count is <= 0 or > PdfScanEvidence.MaxSelection ||
            _items.Any(i => i is not
                { Root: null, Readable: true, CloudOnly: false, Kind: FileKind.Document, Format: "pdf", Ext: ".pdf" }) ||
            FindOcrLeaf(_menuRoots) is null) return;

        var items = _items;
        string prior = _sub.Text;
        var ct = _inspectionCancellation.Token;
        try
        {
            var observations = await Task.Run(() => BoundedPdfScan.Inspect(items, ct), ct);
            if (IsDisposed || Disposing || ct.IsCancellationRequested || _phase != Phase.Menu ||
                !ReferenceEquals(items, _items) || _sub.Text != prior || FindOcrLeaf(_menuRoots) is not { } leaf) return;
            string text = PdfHintText(BoundedPdfScan.Hint(leaf, items, observations));
            _sub.Text = text;
            Announce(_sub, text);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    static ActionMenuLeaf? FindOcrLeaf(IEnumerable<ActionMenuNode> nodes)
    {
        foreach (var node in nodes)
        {
            if (node is ActionMenuLeaf leaf && leaf.Action.Id == "doc.pdf.ocr") return leaf;
            if (node is ActionMenuBranch branch && FindOcrLeaf(branch.Children) is { } sub) return sub;
        }
        return null;
    }

    internal static string PdfHintText(PdfOcrHint hint) => hint switch
    {
        PdfOcrHint.Recommend => Loc.T("menu.pdfScanRecommend", "Image-only pages found. Try OCR PDF."),
        PdfOcrHint.MissingTools => Loc.T("menu.pdfScanMissingTools", "Image-only pages found. OCR PDF needs additional tools."),
        PdfOcrHint.TextLayer => Loc.T("menu.pdfScanTextLayer", "A PDF text layer was found."),
        _ => Loc.T("menu.pdfScanUnknown", "PDF scan status is unknown."),
    };
}
