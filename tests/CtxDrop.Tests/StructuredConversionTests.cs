using System.Text;
using System.Text.Json;

namespace CtxDrop.Tests;

public sealed class StructuredConversionTests
{
    [Fact]
    public void Json_to_yaml_round_trips_types_and_arbitrary_precision_numbers()
    {
        const string input = """{"true":"null","escape":"\t\n\r\u0000","unicode":"Caf\u00e9 \ud83d\ude80","ints":[9007199254740993,-0,2.56e+1024],"values":[true,false,null,"false","2026-12-18","01",{},[]]}""";
        var yaml = StructuredDataConversions.JsonToYaml(input);
        using var result = JsonDocument.Parse(StructuredDataConversions.YamlToJson(yaml));
        using var expected = JsonDocument.Parse(input);
        Assert.True(JsonElement.DeepEquals(expected.RootElement, result.RootElement));
        Assert.Equal("9007199254740993", result.RootElement.GetProperty("ints")[0].GetRawText());
        Assert.Equal("2.56e+1024", result.RootElement.GetProperty("ints")[2].GetRawText());
        Assert.Equal("-0", result.RootElement.GetProperty("ints")[1].GetRawText());
        Assert.Contains("\"true\": \"null\"", yaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Yaml_resolution_keeps_quoted_and_non_json_literals_as_strings()
    {
        const string yaml = """
            status: true
            empty:
            integer: 42
            decimal: 12.5e-2
            date: 2026-12-18
            leading: 01
            legacy: yes
            quoted: "12"
            block: |-
              1
            """;
        using var parsed = JsonDocument.Parse(StructuredDataConversions.YamlToJson(yaml));
        var doc = parsed.RootElement;
        Assert.True(doc.GetProperty("status").GetBoolean());
        Assert.Equal(JsonValueKind.Null, doc.GetProperty("empty").ValueKind);
        Assert.Equal(42, doc.GetProperty("integer").GetInt32());
        Assert.Equal("12.5e-2", doc.GetProperty("decimal").GetRawText());
        Assert.Equal("2026-12-18", doc.GetProperty("date").GetString());
        Assert.Equal("01", doc.GetProperty("leading").GetString());
        Assert.Equal("yes", doc.GetProperty("legacy").GetString());
        Assert.Equal("12", doc.GetProperty("quoted").GetString());
        Assert.Equal("1", doc.GetProperty("block").GetString());
    }

    [Theory]
    [InlineData("one: &anchor value\ntwo: *anchor")]
    [InlineData("one: !custom value")]
    [InlineData("one: !!str value")]
    [InlineData("one: first\n---\ntwo: second")]
    [InlineData("one: first\n'one': second")]
    [InlineData("<<: [x]")]
    [InlineData("true: value")]
    [InlineData("? [a, b]\n: value")]
    [InlineData("one: [missing-end")]
    public void Unsupported_or_malformed_yaml_is_refused(string input) =>
        Assert.Throws<ToolException>(() => StructuredDataConversions.YamlToJson(input));

    [Theory]
    [InlineData("""{"a": 1, "a": 2}""")]
    [InlineData("""{"a": [1, 2,]}""")]
    [InlineData("""{"a": "\uD800"}""")]
    public void Duplicate_or_malformed_json_is_refused(string input) =>
        Assert.Throws<ToolException>(() => StructuredDataConversions.JsonToYaml(input));

    [Fact]
    public void Deep_documents_and_cancellation_are_bounded()
    {
        var tooDeep = new string('[', 65) + "0" + new string(']', 65);
        Assert.Throws<ToolException>(() => StructuredDataConversions.JsonToYaml(tooDeep));
        Assert.Throws<ToolException>(() => StructuredDataConversions.YamlToJson(tooDeep));
        var canceled = new CancellationToken(canceled: true);
        Assert.Throws<OperationCanceledException>(() => StructuredDataConversions.JsonToYaml("null", canceled));
        Assert.Throws<OperationCanceledException>(() => StructuredDataConversions.YamlToJson("null", canceled));
    }

    static Task<System.Text.Json.Nodes.JsonObject> Run(string id, string path) =>
        Automation.RunAsync(new(id, [path], new Dictionary<string, string>(), null),
            new Settings(), null, CancellationToken.None);

    [Fact]
    public async Task Native_jobs_keep_existing_outputs_and_refuse_invalid_input_without_partial_files()
    {
        using var dir = new TestDir();
        var unicode = new UnicodeEncoding(false, true, true);
        byte[] bytes = [.. unicode.GetPreamble(), .. unicode.GetBytes("""{"name":"Café","code":"02"}""")];
        var input = dir.File("entry.json", bytes);
        var sentinel = dir.File("entry.yaml", "keep me"u8.ToArray());
        var converted = await Run("text.json.yaml", input);
        Assert.True(converted["ok"]!.GetValue<bool>(), converted.ToJsonString());
        var result = Assert.Single(converted["outputs"]!.AsArray())!.GetValue<string>();
        Assert.EndsWith("entry_2.yaml", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"code\": \"02\"", await File.ReadAllTextAsync(result));
        var back = await Run("text.yaml.json", result);
        Assert.True(back["ok"]!.GetValue<bool>(), back.ToJsonString());
        Assert.Equal("keep me", await File.ReadAllTextAsync(sentinel));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(input));
        var malformed = dir.File("malformed.yml", "x: bad\nx: bad"u8.ToArray());
        var rejected = await Run("text.yaml.json", malformed);
        Assert.False(rejected["ok"]!.GetValue<bool>());
        Assert.Empty(rejected["outputs"]!.AsArray());
        Assert.False(File.Exists(Path.Combine(dir.Path, "malformed.json")));
        Assert.DoesNotContain(Directory.EnumerateFiles(dir.Path), f => f.Contains(".partial", StringComparison.Ordinal));
    }
}
