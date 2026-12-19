using PdfSharp.Drawing;
using PdfSharp.Pdf;
using System.Drawing;
using System.Drawing.Imaging;
using PdfPigDocument = UglyToad.PdfPig.PdfDocument;

namespace CtxDrop.Tests;

public sealed class PdfScanEvidenceTests
{
    [Theory]
    [InlineData("scanned", "Scanned")]
    [InlineData("text", "TextLayer")]
    [InlineData("mixed", "Unknown")]
    [InlineData("blank", "Unknown")]
    [InlineData("thumbnail", "Unknown")]
    [InlineData("encrypted", "Unknown")]
    [InlineData("too-many-pages", "Unknown")]
    [InlineData("malformed", "Unknown")]
    public void PdfPig_metadata_from_owned_fixtures_classifies_conservatively(string shape, string expected)
    {
        using var dir = new TestDir();
        var path = dir.File(shape + ".pdf", Fixture(shape));
        Assert.Equal(expected, ObserveOwnedFixture(path).ToString());
        Assert.Single(Directory.EnumerateFileSystemEntries(dir.Path));
    }

    [Fact]
    public void Manual_ocr_menu_is_independent_of_evidence_and_readiness_controls_promotion()
    {
        using var dir = new TestDir();
        var scannedPath = dir.File("scanned.pdf", Fixture("scanned"));
        var mixedPath = dir.File("mixed.pdf", Fixture("mixed"));
        var scanned = Make.Item(scannedPath, dir.Path);
        var mixed = Make.Item(mixedPath, dir.Path);
        var actions = ActionRegistry.Create(Make.Settings());
        var observations = new Dictionary<string, PdfScanStatus>(PathIdentity.Comparer)
        {
            [scanned.Path] = ObserveOwnedFixture(scannedPath),
            [mixed.Path] = ObserveOwnedFixture(mixedPath),
        };
        var both = new[] { scanned, mixed };

        var onlyLeaf = FindOcr(actions, [scanned], haveTools: true);
        Assert.True(onlyLeaf.Enabled);
        Assert.Same(scanned, Assert.Single(onlyLeaf.Targets));
        Assert.True(PdfScanEvidence.ShouldRecommend(onlyLeaf, [scanned], observations));
        Assert.False(PdfScanEvidence.ShouldRecommend(onlyLeaf, [scanned], new Dictionary<string, PdfScanStatus>()));

        var mixedLeaf = FindOcr(actions, both, haveTools: true);
        Assert.True(mixedLeaf.Enabled);
        Assert.Equal(both, mixedLeaf.Targets);
        Assert.False(PdfScanEvidence.ShouldRecommend(mixedLeaf, both, observations));
        Assert.False(PdfScanEvidence.ShouldRecommend(onlyLeaf, both, observations));

        var disabled = FindOcr(actions, [scanned], haveTools: false);
        Assert.False(disabled.Enabled);
        Assert.Contains("Tesseract", disabled.UnavailableReason);
        Assert.False(PdfScanEvidence.ShouldRecommend(disabled, [scanned], observations));
    }

    [Fact]
    public void Partial_and_oversized_observations_never_promote()
    {
        PdfScanPage scan = new(PdfPageTextEvidence.Absent, PageSizedRaster: true);
        Assert.Equal(PdfScanStatus.Unknown, PdfScanEvidence.Classify(100, 1, false, false, [scan]));
        Assert.Equal(PdfScanStatus.Unknown, PdfScanEvidence.Classify(100, 2, false, true, [scan]));
        Assert.Equal(PdfScanStatus.Unknown, PdfScanEvidence.Classify(PdfScanEvidence.MaxInputBytes + 1L, 1, false, true, [scan]));
        Assert.Equal(PdfScanStatus.Unknown, PdfScanEvidence.Classify(100, 1, false, true,
            [new(PdfPageTextEvidence.Unknown, PageSizedRaster: true)]));
        Assert.False(PdfScanEvidence.IsPageSizedRaster(100, 100, 0, 0, 290, 100, 500, 500));
        Assert.False(PdfScanEvidence.IsPageSizedRaster(100, 100, 0, 0, 100, 100, 50, 50));
    }

    static ActionMenuLeaf FindOcr(IReadOnlyList<DropAction> actions, IReadOnlyList<InputItem> selection, bool haveTools)
    {
        var tools = Enum.GetValues<Capability>().ToDictionary(c => c, _ => (string?)null);
        if (haveTools) tools[Capability.Tesseract] = "test-tesseract";
        var siblings = new Dictionary<(Capability, string), string?>
        {
            [(Capability.Poppler, "pdftoppm.exe")] = haveTools ? "test-pdftoppm" : null,
        };
        var caps = new CapabilityRegistry(tools, siblings);
        var tree = ActionMenuTree.Build(actions, selection, MenuContentEvidence.Inspect(selection),
            ActionMenuTree.UnavailableReasons(actions, selection, caps));
        return Assert.Single(Leaves(tree), leaf => leaf.Action.Id == "doc.pdf.ocr");

        static IEnumerable<ActionMenuLeaf> Leaves(IEnumerable<ActionMenuNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (node is ActionMenuLeaf leaf) yield return leaf;
                if (node is ActionMenuBranch branch)
                    foreach (var nested in Leaves(branch.Children)) yield return nested;
            }
        }
    }

    // Only used for test-owned synthetic files. A bounded parser or independently approved
    // tool trust policy is required before this can run on a user's drop behind the menu.
    static PdfScanStatus ObserveOwnedFixture(string path)
    {
        try
        {
            using var input = File.OpenRead(path);
            using var pdf = PdfPigDocument.Open(input);
            if (pdf.IsEncrypted || pdf.NumberOfPages > PdfScanEvidence.MaxPages) return PdfScanStatus.Unknown;
            var pages = pdf.GetPages().Select(page =>
            {
                var text = page.Letters.Any(letter => !string.IsNullOrWhiteSpace(letter.Value))
                    ? PdfPageTextEvidence.Present : PdfPageTextEvidence.Absent;
                bool raster = page.GetImages().Any(i => !i.IsImageMask
                    && PdfScanEvidence.IsPageSizedRaster(page.Width, page.Height,
                        i.BoundingBox.Left, i.BoundingBox.Bottom, i.BoundingBox.Right, i.BoundingBox.Top, i.WidthInSamples, i.HeightInSamples));
                return new PdfScanPage(text, raster);
            }).ToArray();
            return PdfScanEvidence.Classify(input.Length, pdf.NumberOfPages, pdf.IsEncrypted, true, pages);
        }
        catch (UglyToad.PdfPig.Exceptions.PdfDocumentEncryptedException)
        {
            return PdfScanStatus.Unknown;
        }
        catch (UglyToad.PdfPig.Core.PdfDocumentFormatException) when (Path.GetFileName(path) == "malformed.pdf")
        {
            return PdfScanStatus.Unknown;
        }
    }

    static byte[] Fixture(string shape)
    {
        if (shape == "malformed") return "%PDF-1.7\nnot a valid PDF\n%%EOF"u8.ToArray();
        if (shape == "text")
        {
            using var text = new MemoryStream();
            PlainTextPdf.Write(text, "Synthetic text layer", default);
            return text.ToArray();
        }

        using var pdf = new PdfDocument();
        using var bitmap = new Bitmap(240, 240);
        using (var paint = Graphics.FromImage(bitmap))
        {
            paint.Clear(Color.White);
            paint.FillRectangle(Brushes.Black, 25, 35, 185, 18);
            paint.FillRectangle(Brushes.Black, 25, 65, 148, 16);
        }
        using var png = new MemoryStream();
        bitmap.Save(png, ImageFormat.Png);
        png.Position = 0;
        using var raster = XImage.FromStream(png);
        var page = pdf.AddPage();
        page.Width = XUnit.FromPoint(180);
        page.Height = XUnit.FromPoint(180);
        if (shape is "scanned" or "mixed" or "thumbnail")
        {
            using var graphics = XGraphics.FromPdfPage(page);
            if (shape == "thumbnail") graphics.DrawImage(raster, 40, 40, 90, 90);
            else graphics.DrawImage(raster, 0, 0, 180, 180);
        }
        if (shape == "encrypted") pdf.SecuritySettings.UserPassword = "synthetic";
        if (shape == "too-many-pages")
            for (int i = 0; i < PdfScanEvidence.MaxPages; i++) pdf.AddPage();
        if (shape == "mixed")
        {
            using var text = new MemoryStream(Fixture("text"));
            using var imported = PdfSharp.Pdf.IO.PdfReader.Open(text, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
            pdf.AddPage(imported.Pages[0]);
        }
        using var file = new MemoryStream();
        pdf.Save(file, closeStream: false);
        return file.ToArray();
    }
}
