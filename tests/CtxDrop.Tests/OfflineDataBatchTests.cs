using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class OfflineDataBatchTests
{
    public static TheoryData<string, string, string, string, string> Cases => new()
    {
        { "text.csv.jsonl", "csv", "jsonl", "name,code\nzoe,001\n", "{\"name\":\"zoe\",\"code\":\"001\"}" },
        { "text.tsv.jsonl", "tsv", "jsonl", "name\tcode\nzoe\t001\n", "{\"name\":\"zoe\",\"code\":\"001\"}" },
        { "text.json.jsonl", "json", "jsonl", "[{\"id\":9007199254740993,\"note\":\"one\\ntwo\"},{\"id\":2}]", "9007199254740993" },
        { "text.jsonl.json", "jsonl", "json", "{\"name\":\"Sam\",\"n\":1}\n{\"name\":\"Sam\",\"n\":2}\n", "\"n\":2" },
        { "text.jsonl.yaml", "jsonl", "yaml", "{\"price\":9007199254740993,\"word\":\"true\"}\n", "9007199254740993" },
        { "text.json.tsv", "json", "tsv", "[{\"a\":\"001\",\"b\":true},{\"a\":null}]", "001\ttrue" },
        { "text.jsonl.tsv", "jsonl", "tsv", "{\"name\":\"Zoë\",\"city\":\"München\"}\n", "Zoë\tMünchen" },
        { "text.csv.html", "csv", "html", "name,code\n<b>,=1+1\n", "&lt;b&gt;" },
        { "text.tsv.html", "tsv", "html", "name\tcode\n<b>\t=1+1\n", "&lt;b&gt;" },
        { "text.json.html", "json", "html", "[{\"tag\":\"<b>\"}]", "&lt;b&gt;" },
        { "text.jsonl.html", "jsonl", "html", "{\"tag\":\"<b>\"}\n", "&lt;b&gt;" },
        { "text.ini.json", "ini", "json", "version=001\n[release]\nmode=stable\n", "\"stable\"" },
        { "text.ini.yaml", "ini", "yaml", "version=001\n[release]\nmode=stable\n", "stable" },
        { "text.tsv.xlsx", "tsv", "xlsx", "code\tlabel\n001\t=1+1\n", "001" },
        { "doc.xlsx.tsv.native", "xlsx", "tsv", "", "001\t=1+1" },
        { "text.json.xlsx", "json", "xlsx", "[{\"code\":\"001\",\"label\":\"=1+1\"}]", "001" },
        { "text.jsonl.xlsx", "jsonl", "xlsx", "{\"code\":\"001\",\"label\":\"=1+1\"}\n", "001" },
        { "doc.xlsx.json.native", "xlsx", "json", "", "{\"code\":\"001\",\"label\":\"=1+1\"}" },
        { "doc.xlsx.jsonl.native", "xlsx", "jsonl", "", "{\"code\":\"001\",\"label\":\"=1+1\"}" },
        { "doc.xlsx.html.native", "xlsx", "html", "", "<td>001</td><td>=1+1</td>" },
        { "text.csv.yaml", "csv", "yaml", "code,label\n001,word\n", "\"001\"" },
        { "text.tsv.yaml", "tsv", "yaml", "code\tlabel\n001\tword\n", "\"001\"" },
        { "doc.xlsx.yaml.native", "xlsx", "yaml", "", "\"001\"" },
        { "text.yaml.jsonl", "yaml", "jsonl", "- id: 9007199254740993\n  note: {ready: true}\n", "\"note\":{\"ready\":true}" },
        { "text.yaml.csv", "yml", "csv", "- code: 001\n  label: 'x,y'\n", "001,\"x,y\"" },
        { "text.yaml.tsv", "yaml", "tsv", "- code: 001\n  label: false\n", "001\tfalse" },
        { "text.yaml.html", "yml", "html", "- code: 001\n  label: '<em>x</em>'\n", "&lt;em&gt;x&lt;/em&gt;" },
        { "text.yaml.xlsx", "yml", "xlsx", "- code: 001\n  label: '=1+1'\n", "001" },
        { "text.json.sqlite", "json", "sqlite", "[{\"code\":\"001\",\"label\":\"=1+1\"}]", "001" },
        { "text.jsonl.sqlite", "jsonl", "sqlite", "{\"code\":\"001\",\"label\":\"=1+1\"}\n", "001" },
        { "text.yaml.sqlite", "yaml", "sqlite", "- code: 001\n  label: '=1+1'\n", "001" },
        { "text.tsv.sqlite", "tsv", "sqlite", "code\tlabel\n001\t=1+1\n", "001" },
    };

    [Fact]
    public async Task Json_workbook_keeps_large_numbers_and_formula_like_strings_as_text()
    {
        using var dir = new TestDir();
        string input = dir.File("flat.json", "[{\"check\":\"=1+1\",\"id\":9007199254740993},{\"late\":\"found\",\"id\":null}]");
        var result = await Automation.RunAsync(new("text.json.xlsx", [input], new Dictionary<string, string>(), null), new Settings(), null, default);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        string workbook = Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
        var cells = SpreadsheetCsv.Read(workbook, default);
        Assert.Equal(new[] { "check", "id", "late" }, cells[0]);
        Assert.Equal(new[] { "=1+1", "9007199254740993", "" }, cells[1]);
        Assert.Equal(new[] { "", "", "found" }, cells[2]);
        using var zip = System.IO.Compression.ZipFile.OpenRead(workbook);
        using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var xml = System.Xml.Linq.XDocument.Load(sheet);
        Assert.DoesNotContain(xml.Descendants(), el => el.Name.LocalName == "f");
        Assert.All(xml.Descendants().Where(el => el.Name.LocalName == "c"), cell => Assert.Equal("inlineStr", (string?)cell.Attribute("t")));
    }

    [Fact]
    public async Task Xlsx_jsonl_keeps_sparse_cells_and_rejects_ambiguous_headers()
    {
        using var dir = new TestDir();
        string input = Path.Combine(dir.Path, "sparse.xlsx");
        SpreadsheetCsv.Write(input, [["a", "b", "c"], ["x", "", "z"], ["", "y"]], default);
        var result = await Automation.RunAsync(new("doc.xlsx.jsonl.native", [input], new Dictionary<string, string>(), null), new Settings(), null, default);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        var lines = await File.ReadAllLinesAsync(Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>());
        Assert.Equal(new[] { "{\"a\":\"x\",\"b\":\"\",\"c\":\"z\"}", "{\"a\":\"\",\"b\":\"y\",\"c\":\"\"}" }, lines);
        string bad = Path.Combine(dir.Path, "duplicate.xlsx");
        SpreadsheetCsv.Write(bad, [["a", "a"], ["one", "two"]], default);
        var rejected = await Automation.RunAsync(new("doc.xlsx.jsonl.native", [bad], new Dictionary<string, string>(), null), new Settings(), null, default);
        Assert.False(rejected["ok"]!.GetValue<bool>(), rejected.ToJsonString());
        Assert.Contains("column 2", rejected.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(rejected["outputs"]!.AsArray());
        Assert.False(File.Exists(Path.ChangeExtension(bad, ".jsonl")));
    }

    [Fact]
    public void Quoted_multiline_cells_and_formula_like_values_are_literal()
    {
        string input = "name,body,formula\r\n001,\"a & <script>\r\nb\",=1+1\r\n";
        string html = Handlers.RenderOfflineData(input, OfflineDataFormat.CsvHtml, default);
        Assert.Contains("default-src 'none'", html);
        Assert.Contains("<th scope=\"col\">body</th>", html);
        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<td>a &amp; &lt;script&gt;\r\nb</td><td>=1+1</td>", html);
        var json = Handlers.RenderOfflineData(input, OfflineDataFormat.CsvJsonl, default);
        Assert.Single(json.TrimEnd('\n').Split('\n'));
        using var value = JsonDocument.Parse(json);
        Assert.Equal("001", value.RootElement.GetProperty("name").GetString());
        Assert.Equal("a & <script>\r\nb", value.RootElement.GetProperty("body").GetString());
        Assert.Equal("=1+1", value.RootElement.GetProperty("formula").GetString());
    }

    [Fact]
    public void Jsonl_roundtrip_keeps_rows_same_value_names_and_large_numbers()
    {
        const string source = "[{\"name\":\"Sam\",\"n\":9007199254740993,\"memo\":\"one\\ntwo\"},{\"name\":\"Sam\",\"n\":2}]";
        string jsonl = Handlers.RenderOfflineData(source, OfflineDataFormat.JsonJsonl, default);
        Assert.Equal(2, jsonl.TrimEnd('\n').Split('\n').Length);
        using var json = JsonDocument.Parse(Handlers.RenderOfflineData(jsonl, OfflineDataFormat.JsonlJson, default));
        Assert.Equal("9007199254740993", json.RootElement[0].GetProperty("n").GetRawText());
        Assert.Equal("one\ntwo", json.RootElement[0].GetProperty("memo").GetString());
        Assert.Equal("Sam", json.RootElement[1].GetProperty("name").GetString());
        Assert.Equal(2, json.RootElement[1].GetProperty("n").GetInt32());
    }

    [Theory]
    [InlineData("text.csv.jsonl", "csv", "jsonl", "a,b\n1,2\n3", "record 3")]
    [InlineData("text.tsv.jsonl", "tsv", "jsonl", "a\ta\n1\t2", "unique")]
    [InlineData("text.csv.html", "csv", "html", "a,b\n1,2\n3,4,5", "record 3")]
    [InlineData("text.jsonl.json", "jsonl", "json", "{\"a\":1}\n{\"a\":2}\n{\"a\":}", "line 3")]
    [InlineData("text.jsonl.tsv", "jsonl", "tsv", "{\"a\":1}\n{\"a\":1,\"a\":2}", "duplicate")]
    [InlineData("text.json.jsonl", "json", "jsonl", "[{\"nested\":{\"a\":1,\"a\":2}}]", "duplicate")]
    [InlineData("text.json.html", "json", "html", "[{\"a\":[1,2]}]", "flat")]
    [InlineData("text.ini.json", "ini", "json", "[group]\na=1\n[GROUP]\nb=2", "repeats")]
    [InlineData("text.ini.yaml", "ini", "yaml", "A=1\na=2", "repeated")]
    [InlineData("text.jsonl.json", "jsonl", "json", "{\"memo\":\"raw\nnewline\"}", "line 1")]
    [InlineData("text.yaml.csv", "yaml", "csv", "- code: 1\n- code: [2, 3]", "flat")]
    [InlineData("text.yaml.xlsx", "yml", "xlsx", "- code: 1\n  code: 2", "duplicate")]
    [InlineData("text.yaml.jsonl", "yaml", "jsonl", "- &thing {a: 1}\n- *thing", "anchors")]
    [InlineData("text.yaml.tsv", "yaml", "tsv", "- id: 1\n---\n- id: 2", "more than one")]
    [InlineData("text.csv.yaml", "csv", "yaml", "id,id\n1,2", "unique")]
    public async Task Bad_data_keeps_existing_output_and_leaves_no_partial_files(
        string id, string inputExt, string outputExt, string input, string message)
    {
        using var dir = new TestDir();
        byte[] source = [0xef, 0xbb, 0xbf, .. Encoding.UTF8.GetBytes(input)];
        var file = dir.File("data." + inputExt, source);
        var existing = dir.File("data." + outputExt, "existing output"u8.ToArray());
        var run = await Automation.RunAsync(new(id, [file], new Dictionary<string, string>(), null), new Settings(), null, default);
        Assert.False(run["ok"]!.GetValue<bool>(), run.ToJsonString());
        Assert.Contains(message, run.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(run["outputs"]!.AsArray());
        Assert.Equal(source, await File.ReadAllBytesAsync(file));
        Assert.Equal("existing output", await File.ReadAllTextAsync(existing));
        Assert.Equal(2, Directory.GetFiles(dir.Path).Length);
    }

    [Fact]
    public void Ini_keeps_global_section_and_looks_like_number_as_text()
    {
        const string ini = "version = 001\n;ignored\n[server]\nurl=https://example.invalid/?a=b#c\nflag=off\nlabel=\"value\"\n";
        using var doc = JsonDocument.Parse(Handlers.RenderOfflineData(ini, OfflineDataFormat.IniJson, default));
        var section = doc.RootElement.GetProperty("sections").GetProperty("server");
        Assert.Equal("001", doc.RootElement.GetProperty("global").GetProperty("version").GetString());
        Assert.Equal("https://example.invalid/?a=b#c", section.GetProperty("url").GetString());
        Assert.Equal("off", section.GetProperty("flag").GetString());
        Assert.Equal("\"value\"", section.GetProperty("label").GetString());
    }

    [Fact]
    public void Html_retains_duplicate_labels_but_jsonl_does_not_rename_them()
    {
        var source = "same,same\n1,2";
        string html = Handlers.RenderOfflineData(source, OfflineDataFormat.CsvHtml, default);
        Assert.Contains("<th scope=\"col\">same</th><th scope=\"col\">same</th>", html);
        Assert.Throws<ToolException>(() => Handlers.RenderOfflineData(source, OfflineDataFormat.CsvJsonl, default));
    }

    [Fact]
    public void Offline_renderers_enforce_output_limits_and_cancellation()
    {
        string input = "value\n" + new string('&', 3_600_000);
        var error = Assert.Throws<ToolException>(() => Handlers.RenderOfflineData(input, OfflineDataFormat.CsvHtml, default));
        Assert.Contains("16 MiB", error.Message);
        Assert.Throws<OperationCanceledException>(() =>
            Handlers.RenderOfflineData("[{}]", OfflineDataFormat.JsonJsonl, new CancellationToken(true)));
    }

    [Fact]
    public void Empty_sequences_are_preserved_and_nested_objects_are_not_flattened()
    {
        Assert.Equal("", Handlers.RenderOfflineData("[]", OfflineDataFormat.JsonJsonl, default));
        Assert.Equal("[]\n", Handlers.RenderOfflineData("\n\n", OfflineDataFormat.JsonlJson, default));
        Assert.Contains("\"x\":[1]", Handlers.RenderOfflineData("{\"x\":[1]}", OfflineDataFormat.JsonlJson, default));
        Assert.Throws<ToolException>(() => Handlers.RenderOfflineData("{\"x\":[1]}", OfflineDataFormat.JsonlTsv, default));
    }

    [Fact]
    public void Catalog_uses_exact_inputs_and_keeps_every_route_on_the_convert_menu()
    {
        var actions = ActionRegistry.Create(new Settings());
        foreach (var row in Cases)
        {
            // xUnit v2 stores each typed row as its argument array.
            var values = row.ToArray();
            var action = Assert.Single(actions, a => a.Id == (string)values[0]);
            Assert.Equal(new[] { "convert", "data" }, action.MenuPath);
            var descriptor = ActionCatalog.Describe(action);
            string[] inputs = (string)values[1] is "yaml" or "yml" ? [".yaml", ".yml"] : ["." + (string)values[1]];
            Assert.Equal(inputs, descriptor.InputExtensions);
            Assert.Equal((string)values[2], descriptor.OutputExtension);
            Assert.Equal(Capability.None, descriptor.Requires);
        }
    }
}
