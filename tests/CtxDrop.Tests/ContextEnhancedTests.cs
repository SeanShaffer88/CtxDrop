using System.IO.Compression;
using System.Text.Json.Nodes;
using CtxDrop.Domain;

namespace CtxDrop.Tests;

public class ContextEnhancedTests
{
    [Fact]
    public void Bundle_byte_budget_counts_json_escaping_and_structured_values()
    {
        var value = new JsonObject { ["text"] = new string('\u0001', 20), ["cells"] = new JsonArray("value") };
        ContextBundleOperations.ValidateEncodedSize(value, 1024);
        Assert.Throws<ToolException>(() => ContextBundleOperations.ValidateEncodedSize(value, 100));
    }

    static InputItem Item(string path)
    {
        var item = new InputItem { Path = path, BaseDir = Path.GetDirectoryName(path)!, Size = new FileInfo(path).Length };
        Detector.Classify(item);
        return item;
    }

    [Fact]
    public async Task Enhanced_code_adds_exact_line_citations_and_retains_raw_blocks()
    {
        using var dir = new TestDir();
        var path = dir.File("source.py", "import os\n\ndef start():\n    return 1\n@app.get('/hello')\ndef hello():\n    pass\n");
        var result = await ContextObjects.ExtractAsync(Item(path), new(), new ContextExtractionOptions(), CancellationToken.None);
        Assert.Contains(result.Chunks, c => c.Type == "code" && c.Text.Contains("return 1"));
        Assert.Contains(result.Chunks, c => c.Type == "import" && c.Loc.LineStart == 1);
        Assert.Contains(result.Chunks, c => c.Type == "outline" && c.Loc.LineStart == 3);
        Assert.Contains(result.Chunks, c => c.Type == "route" && c.Loc.LineStart == 5);
        Assert.Contains(result.Notes, n => n.Contains("line patterns"));
    }

    [Fact]
    public async Task Data_profiles_count_empty_values_and_numeric_range_without_changing_rows()
    {
        using var dir = new TestDir();
        var path = dir.File("values.csv", "name,amount\na,1\nb,2\nc,\nd,100\n");
        var result = await ContextObjects.ExtractAsync(Item(path), new(), new ContextExtractionOptions(), CancellationToken.None);
        var profile = JsonNode.Parse(Assert.Single(result.Chunks, c => c.Type == "data-profile").Text)!;
        Assert.Equal(4, (int)profile["rows"]!);
        Assert.Equal(1, (int)profile["columns"]![1]!["empty"]!);
        Assert.Equal(1, (double)profile["columns"]![1]!["min"]!);
        Assert.Equal(100, (double)profile["columns"]![1]!["max"]!);
        Assert.Contains(result.Chunks, c => c.Type == "table" && c.Loc.RowEnd == 4);
    }

    [Fact]
    public async Task Bundles_extract_safe_archive_children_and_skip_traversal_without_writes_outside_staging()
    {
        using var dir = new TestDir();
        var archive = Path.Combine(dir.Path, "files.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            foreach (var key in new[] { "notes.txt", "../escape.txt", "nested/data.json" })
            { using var writer = new StreamWriter(zip.CreateEntry(key).Open()); writer.Write(key.EndsWith(".json") ? "[{\"n\":1}]" : "local context"); }
        var options = new ContextExtractionOptions { RecurseArchives = true };
        var result = await ContextBundleOperations.CreateAsync([archive], new(), options, CancellationToken.None);
        Assert.Equal(ContextBundles.Schema, (string?)result["schema"]);
        Assert.Contains(result["files"]!.AsArray(), f => (string?)f?["path"] == "files.zip!/notes.txt" && f["context"] is not null);
        Assert.Contains(result["files"]!.AsArray(), f => (string?)f?["path"] == "files.zip!/../escape.txt" && f["error"] is not null);
        Assert.False(File.Exists(Path.Combine(dir.Path, "escape.txt")));
        Assert.True((bool)result["truncated"]!);
    }

    [Fact]
    public async Task Bundle_serialization_is_deterministic_and_search_has_source_citations()
    {
        using var dir = new TestDir();
        var a = dir.File("a.txt", "phone call with person@example.org");
        var b = dir.File("b.json", "[{\"quantity\":3},{\"quantity\":4}]");
        var first = await ContextBundleOperations.CreateAsync([b, a], new(), new(), CancellationToken.None);
        var second = await ContextBundleOperations.CreateAsync([a, b], new(), new(), CancellationToken.None);
        Assert.Equal(first.ToJsonString(), second.ToJsonString());
        var found = ContextBundles.Search(first, "phone");
        Assert.StartsWith("sha256:", (string?)found["matches"]![0]!["file_id"]);
        Assert.Equal("a.txt", (string?)found["matches"]![0]!["path"]);
    }

    [Fact]
    public void Optional_tiers_validate_before_any_process_and_timestamp_parsers_keep_citations()
    {
        Assert.Throws<ToolException>(() => new ContextExtractionOptions { Speech = true }.Validate());
        Assert.Throws<ArgumentException>(() => new ContextExtractionOptions { FrameOcr = true }.Validate());
        Assert.Throws<ArgumentException>(() => new ContextExtractionOptions { MaxArchiveDepth = 6 }.Validate());
        var chunks = new List<ContextChunk>();
        ContextObjects.TranscriptChunks("""{"transcription":[{"offsets":{"from":100,"to":900},"text":"Local speech"},{"offsets":{"from":-1,"to":9},"text":"invalid"}]}""", chunks);
        Assert.Equal((100, 900, "speech"), (chunks[0].Loc.StartMs, chunks[0].Loc.EndMs, chunks[0].Tier));
        ContextObjects.SilenceChunks(["silence_start: 1.5", "silence_end: 2.25 | silence_duration: 0.75"], chunks);
        Assert.Equal((1500, 2250), (chunks[1].Loc.StartMs, chunks[1].Loc.EndMs));
    }

    [Theory]
    [InlineData("../bad")]
    [InlineData("/absolute")]
    [InlineData("C:/drive")]
    [InlineData("file:stream")]
    [InlineData("a//b")]
    public void Archive_entry_names_cannot_escape_or_name_an_alternate_stream(string path) => Assert.False(ContextBundleOperations.SafeEntry(path));

    [Fact]
    public async Task Parquet_fixture_preserves_nullable_rows_and_profiles_real_decoded_values()
    {
        using var dir = new TestDir();
        var path = Path.Combine(dir.Path, "table.parquet");
        var name = new Parquet.Schema.DataField<string>("name");
        var amount = new Parquet.Schema.DataField<int?>("amount");
        await using (var output = File.Create(path))
        await using (var writer = await Parquet.ParquetWriter.CreateAsync(new Parquet.Schema.ParquetSchema(name, amount), output))
        using (var group = writer.CreateRowGroup())
        {
            await group.WriteAsync(name, new[] { "one", "two", "three" });
            await group.WriteAsync<int>(amount, new ReadOnlyMemory<int?>(new int?[] { 1, null, 9 }));
        }
        var result = await ContextObjects.ExtractAsync(Item(path), new(), new ContextExtractionOptions(), CancellationToken.None);
        Assert.Equal("parquet", result.Extractor);
        var table = Assert.Single(result.Chunks, c => c.Type == "table");
        Assert.Contains("two | ", table.Text);
        var profile = JsonNode.Parse(Assert.Single(result.Chunks, c => c.Type == "data-profile").Text)!;
        Assert.Equal(1, (int)profile["columns"]![1]!["empty"]!);
        Assert.Equal(9, (double)profile["columns"]![1]!["max"]!);
    }

    [Fact]
    public async Task Archive_expansion_charges_each_child_once()
    {
        using var dir = new TestDir();
        var path = Path.Combine(dir.Path, "near-limit.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        { using var writer = new StreamWriter(zip.CreateEntry("payload.txt", CompressionLevel.NoCompression).Open()); writer.Write(new string('x', 1000)); }
        long archiveBytes = new FileInfo(path).Length;
        var result = await ContextBundleOperations.CreateAsync([path], new(), new ContextExtractionOptions
            { RecurseArchives = true, MaxEntryBytes = 1100, MaxTotalBytes = archiveBytes + 1000 }, CancellationToken.None);
        Assert.Contains(result["files"]!.AsArray(), f => (string?)f?["path"] == "near-limit.zip!/payload.txt" && f["context"] is not null);
        Assert.Equal(archiveBytes + 1000, (long)result["budgeted_bytes"]!);
    }

    [Fact]
    public void Pdf_layout_removes_repeated_page_edges_and_keeps_body_text()
    {
        var chunks = Enumerable.Range(1, 3).SelectMany(p => new[] { new ContextChunk("paragraph", "Report", new(Page: p)),
            new ContextChunk("paragraph", "Body " + p, new(Page: p)), new ContextChunk("paragraph", "Page " + p, new(Page: p)) }).ToList();
        var notes = new List<string>();
        ContextObjects.RemoveLayoutHeaders(chunks, 3, notes);
        Assert.Equal(3, chunks.Count);
        Assert.All(chunks, c => Assert.StartsWith("Body", c.Text));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(100)]
    public void Frame_dimensions_bound_both_axes_and_total_pixel_work(int count)
    {
        int axis = ContextObjects.FrameAxis(count);
        Assert.InRange(axis, 1, 1600);
        Assert.True((long)axis * axis * count <= 20_000_000);
    }

    [Fact]
    public async Task Pdf_form_fields_and_table_rows_have_page_citations()
    {
        using var dir = new TestDir();
        var source = System.Text.Encoding.ASCII.GetString(PdfAnnotationTests.Fixture());
        var objects = System.Text.RegularExpressions.Regex.Matches(source, @"(?s)\d+ 0 obj\n(.*?)\nendobj").Select(m => m.Groups[1].Value).ToList();
        objects[0] = "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [9 0 R] >> >>";
        objects[2] = objects[2].Replace("/Annots [6 0 R 7 0 R 8 0 R]", "/Annots [6 0 R 7 0 R 8 0 R 9 0 R]");
        objects.Add("<< /Type /Annot /Subtype /Widget /FT /Tx /T (Customer) /V (Local value) /Rect [20 20 120 40] /P 3 0 R >>");
        var pdf = new System.Text.StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Count; i++) { offsets.Add(pdf.Length); pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n"); }
        int xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets) pdf.Append(offset.ToString("D10", System.Globalization.CultureInfo.InvariantCulture) + " 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        var path = dir.File("form.pdf", System.Text.Encoding.ASCII.GetBytes(pdf.ToString()));
        var defaultResult = await ContextObjects.ExtractAsync(Item(path), new(), new ContextExtractionOptions(), CancellationToken.None);
        Assert.DoesNotContain(defaultResult.Chunks, c => c.Type == "form" || c.Text.Contains("Local value"));
        var result = await ContextObjects.ExtractAsync(Item(path), new(), new ContextExtractionOptions{IncludePdfFormValues=true}, CancellationToken.None);
        Assert.Contains(result.Chunks, c => c.Type == "form" && c.Text == "Customer: Local value" && c.Loc.Page == 1);
        Assert.Contains(result.Chunks, c => c.Type == "table" && c.Text.Contains("ALPHA") && c.Text.Contains("NEIGHBOR") && c.Loc.Page == 1);
        Assert.Contains(result.Chunks, c => c.Type == "comment" && c.Loc.Page == 1);
    }
}
