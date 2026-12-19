using System.Text.Json;

namespace CtxDrop.Tests;

public sealed class ConfigExportTests
{
    [Theory]
    [InlineData("text.json.ini", ".json", """{"count":2,"name":"001","paths":{"home":"C:\\data","what":"a=b"}}""")]
    [InlineData("text.yaml.ini", ".yml", "count: 2\nname: '001'\npaths:\n  home: 'C:\\data'\n  what: 'a=b'\n")]
    public async Task Ini_from_json_or_yaml_preserves_values_as_text(string action, string ext, string data)
    {
        using var dir = new TestDir();
        var input = dir.File("settings" + ext, data);
        var result = await Automation.RunAsync(new(action, [input], new Dictionary<string, string>(), null), new Settings(), null, default);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        string ini = File.ReadAllText(Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>());
        Assert.Equal("count=2\nname=001\n[paths]\nhome=C:\\data\nwhat=a=b\n", ini);
        var import = Handlers.RenderOfflineData(ini, OfflineDataFormat.IniJson, default);
        Assert.Equal(ini, Handlers.RenderConfig(import, ".ini", default));
    }

    [Fact]
    public void Toml_writes_nested_data_with_literal_quoted_keys_and_unicode()
    {
        var result = Handlers.RenderConfig("""{"a.b":[true,{},[],{"line":"a\nb 🌿"}],"zero":"001","n":9223372036854775807,"f":1e-2}""", ".toml", default);
        Assert.Equal("""
            "a.b" = [true, {}, [], {"line" = "a\u000Ab 🌿"}]
            "zero" = "001"
            "n" = 9223372036854775807
            "f" = 1e-2

            """.ReplaceLineEndings("\n"), result);
    }

    [Theory]
    [InlineData(".ini", """{"port":1,"PORT":2}""")]
    [InlineData(".ini", """{"#ignore":1}""")]
    [InlineData(".ini", """{"entry":"a\nb"}""")]
    [InlineData(".ini", """{"entry":" end "}""")]
    [InlineData(".ini", """{"section":{"child":{"x":1}}}""")]
    [InlineData(".toml", """{"a":null}""")]
    [InlineData(".toml", """{"a":9223372036854775808}""")]
    [InlineData(".toml", """{"a":1e5000}""")]
    [InlineData(".toml", """{"a":[{"c":1,"c":2}]}""")]
    public void Unrepresentable_values_fail_instead_of_silently_changing(string format, string input) =>
        Assert.Throws<ToolException>(() => Handlers.RenderConfig(input, format, default));

    [Fact]
    public async Task Config_failure_does_not_replace_an_existing_file()
    {
        using var dir = new TestDir();
        string json = dir.File("settings.json", """{"value":null}""");
        string old = dir.File("settings.toml", "keep");
        var result = await Automation.RunAsync(new("text.json.toml", [json], new Dictionary<string, string>(), null), new Settings(), null, default);
        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Empty(result["outputs"]!.AsArray());
        Assert.Equal("keep", File.ReadAllText(old));
        Assert.Equal(2, Directory.GetFiles(dir.Path).Length);
    }

    [Fact]
    public async Task Excel_sqlite_writes_text_values_without_modifying_workbook()
    {
        if (!WindowsSqliteWriter.IsAvailable || !WindowsSqliteReader.IsAvailable) return;
        using var dir = new TestDir();
        string input = Path.Combine(dir.Path, "sheet.xlsx");
        SpreadsheetCsv.Write(input, [["id", "formula"], ["001", "=1+1"], ["002", ""]], default);
        var original = File.ReadAllBytes(input);
        var result = await Automation.RunAsync(new("doc.xlsx.sqlite.native", [input], new Dictionary<string, string>(), null), new Settings(), null, default);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        string database = Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
        var back = await Automation.RunAsync(new("data.sqlite.json", [database], new Dictionary<string, string> { ["table"] = "data" }, null),
            new Settings(), null, default);
        Assert.True(back["ok"]!.GetValue<bool>(), back.ToJsonString());
        using var actual = JsonDocument.Parse(File.ReadAllBytes(Assert.Single(back["outputs"]!.AsArray())!.GetValue<string>()));
        Assert.Equal("001", actual.RootElement[0].GetProperty("id").GetString());
        Assert.Equal("=1+1", actual.RootElement[0].GetProperty("formula").GetString());
        Assert.Equal("", actual.RootElement[1].GetProperty("formula").GetString());
        Assert.Equal(original, File.ReadAllBytes(input));
    }
}
