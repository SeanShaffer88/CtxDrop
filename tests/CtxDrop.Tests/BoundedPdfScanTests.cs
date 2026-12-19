using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using CtxDrop.UI;
using PdfPigDocument = UglyToad.PdfPig.PdfDocument;

namespace CtxDrop.Tests;

public sealed class BoundedPdfScanTests
{
    [Theory]
    [InlineData("image", "Scanned")]
    [InlineData("text", "TextLayer")]
    [InlineData("thumbnail", "Unknown")]
    [InlineData("blank", "Unknown")]
    [InlineData("flate-image", "Unknown")]
    [InlineData("rotation", "Unknown")]
    [InlineData("mask", "Unknown")]
    [InlineData("mixed", "Unknown")]
    public void Actual_small_pdf_fixtures_use_distinct_evidence_states(string type, string expected)
    {
        using var d = new TestDir();
        var bytes = Fixture(type);
        var path = d.File("owned.pdf", bytes);
        if (type is "image" or "text" or "flate-image")
        {
            using var pdf = PdfPigDocument.Open(path);
            var page = pdf.GetPage(1);
            Assert.Equal(200, page.Width);
            if (type == "text") Assert.Equal("Hello", page.Text);
            else Assert.Single(page.GetImages());
        }
        Assert.Equal(expected, BoundedPdfScan.Analyze(bytes, default).ToString());
        Assert.Single(Directory.EnumerateFileSystemEntries(d.Path));
    }

    [Fact]
    public void Reports_unknown_for_truncated_oversize_or_unverified_revisions()
    {
        var bytes = Fixture("image");
        Assert.Equal(PdfScanStatus.Unknown, BoundedPdfScan.Analyze(bytes[..^10], default));
        Assert.Equal(PdfScanStatus.Unknown, BoundedPdfScan.Analyze([..bytes, .. "unverified"u8], default));
        Assert.Equal(PdfScanStatus.Unknown, BoundedPdfScan.Analyze(new byte[PdfScanEvidence.MaxInputBytes + 1], default));
        Assert.Throws<OperationCanceledException>(() => BoundedPdfScan.Analyze(bytes, new(true)));
    }

    [Fact]
    public void Local_reader_does_not_probe_linked_cloud_or_inaccessible_selection()
    {
        using var d = new TestDir();
        var path = d.File(@"owned\fixture.pdf", Fixture("image"));
        InputItem Item(string name, bool cloud = false) => new()
        {
            Path = name, BaseDir = d.Path, Size = 64000, Kind = FileKind.Document, Format = "pdf",
            CloudOnly = cloud,
        };
        Assert.Empty(BoundedPdfScan.Inspect([Item(path, cloud: true)], default));
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(PdfScanStatus.Unknown, BoundedPdfScan.Inspect([Item(path)], default)[path]);
        var link = Path.Combine(d.Path, "redirect");
        using (var proc = Process.Start(new ProcessStartInfo("cmd.exe",
            ["/c", "mklink", "/J", link, Path.GetDirectoryName(path)!])
            { UseShellExecute = false, CreateNoWindow = true })!)
        {
            Assert.True(proc.WaitForExit(10_000));
            Assert.Equal(0, proc.ExitCode);
        }
        try
        {
            var alias = Path.Combine(link, "fixture.pdf");
            Assert.Throws<IOException>(() => BoundedPdfScan.TryObserve(alias, default));
            Assert.Equal(PdfScanStatus.Unknown, BoundedPdfScan.Inspect([Item(alias)], default)[alias]);
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public void Existing_ocr_leaf_and_keyboard_tree_do_not_change_when_hint_changes()
    {
        using var d = new TestDir();
        var path = d.File("scan.pdf", Fixture("image"));
        var scanned = Make.Item(path, d.Path);
        var ready = Build([scanned], true);
        var observations = new Dictionary<string, PdfScanStatus>(PathIdentity.Comparer)
            { [path] = PdfScanStatus.Scanned };
        var before = Leaves(ready).Select(leaf => leaf.Action.Id).ToArray();
        var leaf = Assert.Single(Leaves(ready), leaf => leaf.Action.Id == "doc.pdf.ocr");
        Assert.True(leaf.Enabled);
        Assert.Equal(PdfOcrHint.Recommend, BoundedPdfScan.Hint(leaf, [scanned], observations));
        Assert.Equal(before, Leaves(ready).Select(other => other.Action.Id));
        foreach (var (poppler, tesseract) in new[] { (false, true), (true, false), (false, false) })
        {
            var unavailable = Build([scanned], poppler, tesseract);
            var disabled = Assert.Single(Leaves(unavailable), item => item.Action.Id == "doc.pdf.ocr");
            Assert.False(disabled.Enabled);
            Assert.Equal(PdfOcrHint.MissingTools, BoundedPdfScan.Hint(disabled, [scanned], observations));
            Assert.Equal(before, Leaves(unavailable).Select(other => other.Action.Id));
        }
        Assert.Equal(PdfOcrHint.Unknown, BoundedPdfScan.Hint(leaf, [scanned], new Dictionary<string, PdfScanStatus>()));
        Assert.NotEqual(MenuForm.PdfHintText(PdfOcrHint.TextLayer), MenuForm.PdfHintText(PdfOcrHint.Unknown));
        Assert.DoesNotContain("&", MenuForm.PdfHintText(PdfOcrHint.Recommend));
        Assert.Equal(PdfScanStatus.Scanned, BoundedPdfScan.Inspect([scanned], default)[path]);
        var text = Make.Item(d.File("plain.pdf", Fixture("text")), d.Path);
        Assert.Equal(PdfOcrHint.Unknown, BoundedPdfScan.Hint(leaf, [scanned, text], observations));
    }

    [Fact]
    public void Refuses_to_recommend_for_a_replaced_file_with_the_same_name_and_length()
    {
        using var d = new TestDir();
        byte[] document = Fixture("image");
        string first = d.File("owned.pdf", document);
        DateTime timestamp = File.GetLastWriteTimeUtc(first);
        var scan = Assert.IsType<BoundedPdfScan.Observation>(BoundedPdfScan.TryObserve(first, default));
        Assert.True(BoundedPdfScan.IsCurrent(scan));
        var replacement = d.File("another.pdf", document);
        File.SetLastWriteTimeUtc(replacement, timestamp);
        File.Move(first, Path.Combine(d.Path, "first.pdf"));
        File.Move(replacement, first);
        Assert.False(BoundedPdfScan.IsCurrent(scan));
    }

    static IReadOnlyList<ActionMenuNode> Build(IReadOnlyList<InputItem> selection, bool havePoppler, bool haveTesseract = true)
    {
        var tools = Enum.GetValues<Capability>().ToDictionary(c => c, _ => (string?)null);
        tools[Capability.Tesseract] = haveTesseract ? "test-tesseract" : null;
        var caps = new CapabilityRegistry(tools, new Dictionary<(Capability, string), string?>
        {
            [(Capability.Poppler, "pdftoppm.exe")] = havePoppler ? "test-pdftoppm" : null,
        });
        var actions = ActionRegistry.Create(Make.Settings());
        return ActionMenuTree.Build(actions, selection, MenuContentEvidence.Inspect(selection),
            ActionMenuTree.UnavailableReasons(actions, selection, caps));
    }

    static IEnumerable<ActionMenuLeaf> Leaves(IEnumerable<ActionMenuNode> nodes) =>
        nodes.SelectMany(node => node switch
        {
            ActionMenuLeaf leaf => [leaf],
            ActionMenuBranch root => Leaves(root.Children),
            _ => [],
        });

    static byte[] Fixture(string type)
    {
        using var buffer = new MemoryStream();
        var offsets = new List<long>();
        void Text(string s) => buffer.Write(Encoding.ASCII.GetBytes(s));
        void Obj(string dict, byte[]? stream = null)
        {
            offsets.Add(buffer.Position);
            Text(FormattableString.Invariant($"{offsets.Count} 0 obj\n<< {dict}"));
            if (stream is not null)
            {
                Text(FormattableString.Invariant($" /Length {stream.Length} >>\nstream\n"));
                buffer.Write(stream);
                Text("\nendstream\n");
            }
            else Text(" >>\n");
            Text("endobj\n");
        }
        bool text = type == "text", mixed = type == "mixed";
        Text("%PDF-1.4\n");
        Obj("/Type /Catalog /Pages 2 0 R");
        Obj(mixed ? "/Type /Pages /Kids [3 0 R 6 0 R] /Count 2" : "/Type /Pages /Kids [3 0 R] /Count 1");
        string common = "/Type /Page /MediaBox [0 0 200 200] /Parent 2 0 R";
        Obj(common + (type == "rotation" ? " /Rotate 90" : "") + (text
            ? " /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R"
            : " /Resources << /XObject << /Im1 5 0 R >> >> /Contents 4 0 R"));
        string commands = type switch
        {
            "text" => "BT /F1 12 Tf 20 40 Td (Hello) Tj ET",
            "thumbnail" => "q 50 0 0 50 0 0 cm /Im1 Do Q",
            "blank" => "q Q",
            _ => "q 200 0 0 200 0 0 cm /Im1 Do Q",
        };
        Obj("", Encoding.ASCII.GetBytes(commands));
        if (text) Obj("/Type /Font /Subtype /Type1 /BaseFont /Helvetica");
        else
        {
            byte[] image = Enumerable.Repeat((byte)127, 200 * 200).ToArray();
            string filter = "";
            if (type == "flate-image")
            {
                using var encoded = new MemoryStream();
                using (var compress = new ZLibStream(encoded, CompressionLevel.Fastest, leaveOpen: true)) compress.Write(image);
                image = encoded.ToArray();
                filter = " /Filter /FlateDecode";
            }
            if (type == "mask") filter = " /Mask [0 80]";
            Obj("/Type /XObject /Subtype /Image /Width 200 /Height 200 /ColorSpace /DeviceGray /BitsPerComponent 8" + filter, image);
        }
        if (mixed)
        {
            Obj(common + " /Resources << /Font << /F1 8 0 R >> >> /Contents 7 0 R");
            Obj("", "BT /F1 12 Tf 20 40 Td (Hello) Tj ET"u8.ToArray());
            Obj("/Type /Font /Subtype /Type1 /BaseFont /Helvetica");
        }
        long at = buffer.Position;
        Text(FormattableString.Invariant($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n"));
        foreach (var offset in offsets) Text(FormattableString.Invariant($"{offset:D10} 00000 n \n"));
        Text(FormattableString.Invariant($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{at}\n%%EOF\n"));
        return buffer.ToArray();
    }
}
