using System.Net;
using System.Text.Json;

namespace CtxDrop.Tests;

public sealed class ExtendedTextTableTests
{
    [Theory]
    [InlineData("text.tsv.md", ".tsv", "id\tbody\n001\t\"<note> | first\nsecond\"\n")]
    [InlineData("text.jsonl.md", ".jsonl", "{\"id\":\"001\",\"body\":\"<note> | first\\nsecond\"}\n")]
    [InlineData("text.yaml.md", ".yml", "- id: '001'\n  body: |-\n    <note> | first\n    second\n")]
    [InlineData("doc.xlsx.md.native", ".xlsx", "")]
    public async Task Table_exports_escape_markup_and_preserve_cells(string id, string extension, string source)
    {
        using var dir = new TestDir();
        string input = Path.Combine(dir.Path, "table" + extension);
        if (extension == ".xlsx")
            SpreadsheetCsv.Write(input, [["id", "body"], ["001", "<note> | first\nsecond"]], default);
        else File.WriteAllText(input, source);
        var result = await Automation.RunAsync(new(id, [input], new Dictionary<string, string>(), null),
            new Settings(), null, default);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        string markdown = File.ReadAllText(Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>());
        Assert.Contains("| id | body |", markdown);
        Assert.Contains("| 001 | &lt;note&gt; \\| first<br>second |", markdown);
        Assert.DoesNotContain("<note>", markdown);
    }

    [Fact]
    public async Task Xml_yaml_retains_namespace_and_ordered_mixed_content()
    {
        using var dir = new TestDir();
        var input = dir.File("mixed.xml", "<doc xmlns='urn:test' xmlns:p='urn:tag'>hello<p:part n='01'/><![CDATA[x & y]]><p:part/>tail</doc>");
        var result = await Automation.RunAsync(new("text.xml.yaml", [input], new Dictionary<string, string>(), null),
            new Settings(), null, default);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        using var yaml = JsonDocument.Parse(StructuredDataConversions.YamlToJson(
            File.ReadAllText(Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>()), default));
        using var original = JsonDocument.Parse(XmlStructuralConversion.ToJson(File.ReadAllBytes(input)));
        Assert.True(JsonElement.DeepEquals(original.RootElement, yaml.RootElement));
    }

    [Fact]
    public async Task Xml_yaml_refuses_doctype_without_touching_existing_output()
    {
        using var dir = new TestDir();
        var input = dir.File("doc.xml", "<!DOCTYPE item><item/>");
        var existing = dir.File("doc.yaml", "keep");
        var result = await Automation.RunAsync(new("text.xml.yaml", [input], new Dictionary<string, string>(), null),
            new Settings(), null, default);
        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Empty(result["outputs"]!.AsArray());
        Assert.Equal("keep", File.ReadAllText(existing));
        Assert.Equal(2, Directory.GetFiles(dir.Path).Length);
    }
}
