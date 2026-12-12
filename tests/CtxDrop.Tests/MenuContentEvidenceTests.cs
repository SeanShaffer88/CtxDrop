using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace CtxDrop.Tests;

public sealed class MenuContentEvidenceTests
{
    static InputItem Item(string path)
    {
        var item = new InputItem { Path = path, BaseDir = Path.GetDirectoryName(path)!, Size = new FileInfo(path).Length };
        Detector.Classify(item); return item;
    }
    static string Zip(TestDir directory, string name, params (string Name, string Value)[] entries)
    {
        string file = Path.Combine(directory.Path, name);
        using var archive = ZipFile.Open(file, ZipArchiveMode.Create);
        foreach (var entry in entries)
        { using var stream = archive.CreateEntry(entry.Name, CompressionLevel.NoCompression).Open(); stream.Write(Encoding.UTF8.GetBytes(entry.Value)); }
        return file;
    }
    [Fact]
    public void Names_do_not_turn_arbitrary_content_into_binary_families_and_magic_still_wins()
    {
        using var dir = new TestDir();
        var fakeImage = Item(dir.File("fake.png", "plain text"));
        var fakePdf = Item(dir.File("fake.pdf", new byte[] { 0, 4, 9, 0, 23 }));
        var realPdf = Item(dir.File("misnamed.png", "%PDF-1.7\noriginal fixture"));
        var facts = MenuContentEvidence.Inspect([fakeImage, fakePdf, realPdf]);
        Assert.False(facts[fakeImage.Path].AllowsContentActions); Assert.False(facts[fakePdf.Path].AllowsContentActions);
        Assert.True(facts[realPdf.Path].AllowsContentActions); Assert.Equal(FileKind.Document, realPdf.Kind);
        // This is menu-only: the existing global extension fallback stays compatible.
        Assert.Equal(FileKind.Image, fakeImage.Kind); Assert.Equal("pdf", fakePdf.Format);
    }
    [Fact]
    public void Office_zip_family_requires_real_structural_names_and_odf_mime()
    {
        using var dir = new TestDir();
        var word = Item(Zip(dir, "word.docx", ("[Content_Types].xml", "fixture"), ("word/document.xml", "fixture")));
        var fake = Item(Zip(dir, "fake.docx", ("unrelated.txt", "fixture")));
        var sheet = Item(Zip(dir, "sheet.ods", ("mimetype", "application/vnd.oasis.opendocument.spreadsheet"), ("content.xml", "fixture"), ("META-INF/manifest.xml", "fixture")));
        var wrong = Item(Zip(dir, "wrong.ods", ("mimetype", "application/vnd.oasis.opendocument.text"), ("content.xml", "fixture"), ("META-INF/manifest.xml", "fixture")));
        var facts = MenuContentEvidence.Inspect([word, fake, sheet, wrong]);
        Assert.True(facts[word.Path].AllowsContentActions); Assert.True(facts[sheet.Path].AllowsContentActions);
        Assert.False(facts[fake.Path].AllowsContentActions); Assert.False(facts[wrong.Path].AllowsContentActions);
    }
    [Fact]
    public void Empty_and_unicode_text_are_supported_but_binary_with_bom_is_not()
    {
        using var dir = new TestDir();
        var files = new[] { Item(dir.File("empty.txt", "")), Item(dir.File("utf16.txt", Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("Hello\n世界")).ToArray())),
            Item(dir.File("utf32.txt", Encoding.UTF32.GetPreamble().Concat(Encoding.UTF32.GetBytes("Hello\n世界")).ToArray())) };
        Assert.All(MenuContentEvidence.Inspect(files).Values, f => Assert.True(f.AllowsContentActions));
        var binary = Item(dir.File("binary.txt", new byte[] { 0xFF, 0xFE, 0, 0, 0, 0, 0, 0 }));
        Assert.False(MenuContentEvidence.Inspect([binary])[binary.Path].AllowsContentActions);
    }
    [Fact]
    public void Evidence_filter_precedes_batch_cardinality_and_does_no_later_io()
    {
        using var dir = new TestDir(); var a = Item(dir.File("a.txt", "first")); var b = Item(dir.File("b.png", "not an image"));
        var action = new DropAction { Id = "test.compare", Title = "Compare", Section = Sections.File, Selection = files => files.Count == 2 ? null : "needs two" };
        var facts = MenuContentEvidence.Inspect([a, b]);
        Assert.Empty(MenuContentEvidence.Targets(action, [a, b], facts));
        File.Delete(a.Path);
        var single = new DropAction { Id = "test.text", Title = "Text", Section = Sections.Text };
        Assert.Same(a, Assert.Single(MenuContentEvidence.Targets(single, [a], facts)));
    }
    [Fact]
    public void Cloud_files_are_not_opened_and_specific_suffixes_need_captured_evidence()
    {
        var cloud = new InputItem { Path = Path.GetFullPath("nonexistent-cloud.png"), BaseDir = Path.GetFullPath("."), Size = 100, Kind = FileKind.Image, Format = "png", CloudOnly = true };
        Assert.False(MenuContentEvidence.Inspect([cloud])[cloud.Path].AllowsContentActions);
        using var dir = new TestDir();
        var fake = Item(Zip(dir, "not-a-comic.cbz", ("unrelated.txt", "text")));
        var comic = Item(Zip(dir, "comic.cbz", ("page.png", "signature not decoded by menu")));
        var action = new DropAction { Id = "comic.extract", Title = "Comic", Section = Sections.Archive };
        var facts = MenuContentEvidence.Inspect([fake, comic]);
        Assert.False(MenuContentEvidence.Allows(action, fake, facts[fake.Path])); Assert.True(MenuContentEvidence.Allows(action, comic, facts[comic.Path]));
    }
    [Fact]
    public void Aggregate_budget_bounds_many_individually_small_zip_inspections()
    {
        using var dir = new TestDir();
        var bytes = new byte[22 + 65535]; Encoding.ASCII.GetBytes("PK\u0005\u0006").CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(20, 2), 65535);
        var inputs = Enumerable.Range(0, 500).Select(i => Item(dir.File("archive-" + i + ".zip", bytes))).ToArray();
        var facts = MenuContentEvidence.Inspect(inputs);
        Assert.True(facts[inputs[0].Path].AllowsContentActions);
        Assert.False(facts[inputs[^1].Path].AllowsContentActions);
        Assert.Contains("shared", facts[inputs[^1].Path].Reason);
    }

    [Fact]
    public void Inspection_cancellation_is_observed_before_any_file_is_opened()
    {
        var input = new InputItem { Path = Path.GetFullPath("not-opened.txt"), BaseDir = Path.GetFullPath("."), Size = 1 };
        Assert.Throws<OperationCanceledException>(() => MenuContentEvidence.Inspect([input], new CancellationToken(true)));
    }

    [Fact]
    public void Zip_directory_budget_refuses_many_entries_before_materializing_names()
    {
        using var dir = new TestDir();
        var entries = Enumerable.Range(0, 2049).Select(i => ("entry" + i, "")).ToArray();
        var input = Item(Zip(dir, "many.zip", entries));
        Assert.False(MenuContentEvidence.Inspect([input])[input.Path].AllowsContentActions);
    }
    [Fact]
    public void Legacy_office_requires_matching_directory_stream_and_pe_requires_pe_signature()
    {
        using var dir = new TestDir(); var bytes = new byte[1024];
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(28, 2), 0xFFFE); BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(30, 2), 9);
        Encoding.Unicode.GetBytes("Workbook\0").CopyTo(bytes, 640);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(704, 2), 18); bytes[706] = 2;
        var sheet = Item(dir.File("sheet.xls", bytes)); var wrong = Item(dir.File("wrong.doc", bytes));
        var facts = MenuContentEvidence.Inspect([sheet, wrong]); Assert.True(facts[sheet.Path].AllowsContentActions); Assert.False(facts[wrong.Path].AllowsContentActions);
        var pe = new byte[132]; pe[0] = (byte)'M'; pe[1] = (byte)'Z'; BinaryPrimitives.WriteInt32LittleEndian(pe.AsSpan(60, 4), 128); Encoding.ASCII.GetBytes("PE\0\0").CopyTo(pe, 128);
        var executable = Item(dir.File("app.exe", pe)); var bad = Item(dir.File("bad.exe", "not executable"));
        var action = ActionRegistry.Create(new Settings { PluginDirectory = "" }).Single(a => a.Id == "file.peinfo");
        facts = MenuContentEvidence.Inspect([executable, bad]); Assert.True(MenuContentEvidence.Allows(action, executable, facts[executable.Path])); Assert.False(MenuContentEvidence.Allows(action, bad, facts[bad.Path]));
    }
    [Theory]
    [InlineData("fodt", "text")]
    [InlineData("fods", "spreadsheet")]
    [InlineData("fodp", "presentation")]
    public void Flat_open_document_family_needs_mime_and_namespace_evidence(string extension, string family)
    {
        using var dir = new TestDir();
        var valid = Item(dir.File("valid." + extension, "<?xml version='1.0'?><office:document xmlns:office='urn:oasis:names:tc:opendocument:xmlns:office:1.0' office:mimetype='application/vnd.oasis.opendocument." + family + "'>"));
        var wrong = Item(dir.File("wrong." + extension, "unrelated text"));
        var facts = MenuContentEvidence.Inspect([valid, wrong]); Assert.True(facts[valid.Path].AllowsContentActions); Assert.False(facts[wrong.Path].AllowsContentActions);
    }
    [Fact]
    public async Task Context_bundle_actions_require_root_schema_and_keep_cited_outputs()
    {
        using var dir = new TestDir();
        string bundle = dir.File("bundle.json", "{\"schema\":\"ctxdrop.bundle/1\",\"files\":[{\"path\":\"notes.txt\",\"context\":{\"file\":{\"id\":\"file-1\"},\"chunks\":[{\"id\":\"chunk-1\",\"type\":\"paragraph\",\"text\":\"Email fixture@example.test\",\"loc\":{\"line_start\":1}}]}}]}");
        var input = Item(bundle);
        var nested = Item(dir.File("nested.json", "{\"nested\":{\"schema\":\"ctxdrop.bundle/1\"},\"text\":\"ctxdrop.bundle/1\"}"));
        var other = Item(dir.File("other.json", "{\"schema\":\"different/1\"}"));
        var facts = MenuContentEvidence.Inspect([input, nested, other]);
        var registry = ActionRegistry.Create(new Settings { PluginDirectory = "" });
        var search = registry.Single(a => a.Id == "context.bundle.search"); var schema = registry.Single(a => a.Id == "context.bundle.schema");
        Assert.Same(input, Assert.Single(MenuContentEvidence.Targets(search, [input, nested, other], facts)));
        Assert.True(schema.Accepts(input)); Assert.False(search.Accepts(other)); Assert.False(search.Accepts(nested));
        var late = Item(dir.File("late-schema.json", "{\"padding\":\"" + new string('x', 700) + "\",\"schema\":\"ctxdrop.bundle/1\",\"files\":[]}"));
        Assert.False(late.IsContextBundle);
        var lateFacts = MenuContentEvidence.Inspect([late]);
        Assert.False(late.IsContextBundle); Assert.Empty(MenuContentEvidence.Targets(search, [late], lateFacts));
        var result = await ContextRequests.SearchAsync(bundle, "fixture", 20, CancellationToken.None);
        Assert.NotEmpty(result["matches"]!.AsArray());
        var projected = await ContextRequests.SchemaAsync("Contacts", bundle, CancellationToken.None);
        Assert.Contains("fixture@example.test", projected.ToJsonString());
        Assert.Contains("needs_reasoning", projected.ToJsonString());
        Assert.Throws<AutomationException>(() => Automation.ResolveParams(search, new Dictionary<string, string> { ["limit"] = "101" }));
        string invalid = dir.File("invalid.json", "{\"schema\":\"ctxdrop.bundle/1\",\"files\":{}}");
        await Assert.ThrowsAsync<AutomationException>(() => ContextRequests.SearchAsync(invalid, "fixture", 20, CancellationToken.None));
    }
}
