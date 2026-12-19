using System.Text;
using System.Text.Json;

namespace CtxDrop.Tests;

public sealed class XmlConversionTests
{
    static JsonDocument Read(string input) =>
        JsonDocument.Parse(XmlStructuralConversion.ToJson(Encoding.UTF8.GetBytes(input)));

    [Fact]
    public void Keeps_expanded_names_and_scope_without_colliding_or_typing_attributes()
    {
        using var output = Read("""<root xmlns="urn:d" xmlns:a="urn:a" xmlns:b="urn:b" x="0" a:x="true" b:x="false"><a:x/><b:x/><child xmlns="" xmlns:a="urn:rebound"><a:x/></child></root>""");
        var root = output.RootElement.GetProperty("document")[0];
        Assert.Equal("urn:d", Name(root));
        Assert.Equal("urn:d", root.GetProperty("namespaces").GetProperty("").GetString());
        Assert.Equal("urn:a", root.GetProperty("namespaces").GetProperty("a").GetString());
        Assert.Equal("urn:b", root.GetProperty("namespaces").GetProperty("b").GetString());
        var attributes = root.GetProperty("attributes");
        Assert.Equal(new[] { "", "urn:a", "urn:b" }, attributes.EnumerateArray().Select(Name));
        Assert.Equal(new[] { "0", "true", "false" }, attributes.EnumerateArray().Select(x => x.GetProperty("value").GetString()));
        var children = root.GetProperty("content");
        Assert.Equal(new[] { "urn:a", "urn:b", "" }, children.EnumerateArray().Select(Name));
        Assert.Equal("", children[2].GetProperty("namespaces").GetProperty("").GetString());
        Assert.Equal("urn:rebound", Name(children[2].GetProperty("content")[0]));
        Assert.Empty(children[0].GetProperty("content").EnumerateArray());

        static string? Name(JsonElement element) => element.GetProperty("name").GetProperty("namespace").GetString();
    }

    [Fact]
    public void Keeps_ordered_mixed_content_comments_pi_and_repeated_elements()
    {
        using var output = Read("<!--head--><?mode use?><r>lead &amp; 01<![CDATA[<middle>]]><x/>same<x></x>same<!--tail--></r>");
        var document = output.RootElement.GetProperty("document");
        Assert.Equal("head", document[0].GetProperty("value").GetString());
        Assert.Equal("mode", document[1].GetProperty("target").GetString());
        var content = document[2].GetProperty("content");
        Assert.Equal(new[] { "text", "cdata", "element", "text", "element", "text", "comment" },
            content.EnumerateArray().Select(node => node.GetProperty("kind").GetString()));
        Assert.Equal("lead & 01", content[0].GetProperty("value").GetString());
        Assert.Equal("<middle>", content[1].GetProperty("value").GetString());
        Assert.Equal("same", content[3].GetProperty("value").GetString());
        Assert.Equal("same", content[5].GetProperty("value").GetString());
        Assert.True(JsonElement.DeepEquals(content[2], content[4]));
    }

    [Theory]
    [InlineData("<r><x></r>")]
    [InlineData("<r/><r/>")]
    [InlineData("")]
    [InlineData("<p:r/>")]
    [InlineData("<!DOCTYPE r SYSTEM 'file:///C:/external.xml'><r/>")]
    [InlineData("<!DOCTYPE r [<!ENTITY dangerous SYSTEM 'https://example.invalid/entity'>]><r>&dangerous;</r>")]
    [InlineData("<?xml version='1.0' encoding='iso-8859-1'?><r/>")]
    [InlineData("<?xml version='1.0' encoding='utf-16'?><r/>")]
    public void Malformed_or_unsupported_documents_are_refused(string input) =>
        Assert.Throws<ToolException>(() => Read(input));

    [Fact]
    public void Accepts_bom_marked_utf16_only_when_declaration_matches()
    {
        var utf16 = new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true);
        byte[] matching = [.. utf16.GetPreamble(), .. utf16.GetBytes("<?xml version='1.0' encoding='UTF-16BE'?><r>Caf\u00e9</r>")];
        byte[] mismatching = [.. utf16.GetPreamble(), .. utf16.GetBytes("<?xml version='1.0' encoding='UTF-16LE'?><r/>")];
        using var output = JsonDocument.Parse(XmlStructuralConversion.ToJson(matching));
        Assert.Equal("Caf\u00e9", output.RootElement.GetProperty("document")[0]
            .GetProperty("content")[0].GetProperty("value").GetString());
        Assert.Throws<ToolException>(() => XmlStructuralConversion.ToJson(mismatching));
        Assert.Throws<ToolException>(() => XmlStructuralConversion.ToJson([0x3c, 0x72, 0x3e, 0xc3, 0x3c, 0x2f, 0x72, 0x3e]));
    }

    [Fact]
    public void Enforces_size_nesting_event_output_and_cancellation_bounds()
    {
        Assert.Throws<ToolException>(() => XmlStructuralConversion.ToJson(new byte[4 * 1024 * 1024 + 1]));
        Assert.Contains("nesting", Assert.Throws<ToolException>(() =>
            Read(string.Concat(Enumerable.Repeat("<x>", 65)) + string.Concat(Enumerable.Repeat("</x>", 65)))).Message);
        Assert.Contains("events", Assert.Throws<ToolException>(() =>
            Read("<r>" + string.Concat(Enumerable.Repeat("<!--x-->", 100_000)) + "</r>")).Message);
        Assert.Contains("16 MiB", Assert.Throws<ToolException>(() =>
            Read("<r>" + new string('\u0800', 1_000_000) +
                string.Concat(Enumerable.Repeat("<x/>", 75_000)) + "</r>")).Message);
        Assert.Throws<OperationCanceledException>(() =>
            XmlStructuralConversion.ToJson("<r/>"u8, new CancellationToken(canceled: true)));
    }

    static Task<System.Text.Json.Nodes.JsonObject> Run(string path) =>
        Automation.RunAsync(new("text.xml.json", [path], new Dictionary<string, string>(), null),
            new Settings(), null, CancellationToken.None);

    [Fact]
    public async Task Automation_writes_structural_json_without_overwrite_or_partial_output()
    {
        using var dir = new TestDir();
        var input = dir.File("entry.xml", "<r><entry/></r>"u8.ToArray());
        var sentinel = dir.File("entry.json", "keep me"u8.ToArray());
        var result = await Run(input);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        var path = Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
        Assert.EndsWith("entry_2.json", path, StringComparison.OrdinalIgnoreCase);
        using var output = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
        Assert.Equal("r", output.RootElement.GetProperty("document")[0].GetProperty("name").GetProperty("local").GetString());
        Assert.Equal("keep me", await File.ReadAllTextAsync(sentinel));
        Assert.Equal("<r><entry/></r>", await File.ReadAllTextAsync(input));
        var malformed = dir.File("malformed.xml", "<r>"u8.ToArray());
        var failure = await Run(malformed);
        Assert.False(failure["ok"]!.GetValue<bool>());
        Assert.Empty(failure["outputs"]!.AsArray());
        Assert.False(File.Exists(Path.Combine(dir.Path, "malformed.json")));
        Assert.DoesNotContain(Directory.EnumerateFiles(dir.Path), f => f.Contains(".partial", StringComparison.Ordinal));
    }
}
