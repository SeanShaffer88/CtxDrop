using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class TabularJsonConversionTests
{
    const string TsvAction = "text.tsv.json";
    const string JsonlAction = "text.jsonl.csv";

    [Fact]
    public async Task TsvToJsonKeepsStringCellsTabsAndNewlinesAndNeverOverwrites()
    {
        using var dir = new TestDir();
        const string tsv = "id\tnote\tempty\r\n0012\t\"a\tb\n\"\"caf\u00e9, \u732b\"\"\"\t\r\n";
        byte[] source = [.. new UTF8Encoding(true).GetPreamble(), .. Encoding.UTF8.GetBytes(tsv)];
        var input = dir.File("table.TSV", source);
        var existing = dir.File("table.json", "keep me"u8.ToArray());
        var result = await Run(TsvAction, input);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        var path = Output(result);
        Assert.Equal(Path.Combine(dir.Path, "table_2.json"), path);
        using var json = JsonDocument.Parse(await File.ReadAllBytesAsync(path));
        var row = Assert.Single(json.RootElement.EnumerateArray());
        Assert.Equal(JsonValueKind.String, row.GetProperty("id").ValueKind);
        Assert.Equal("0012", row.GetProperty("id").GetString());
        Assert.Equal("a\tb\n\"caf\u00e9, \u732b\"", row.GetProperty("note").GetString());
        Assert.Equal("", row.GetProperty("empty").GetString());
        Assert.Equal("keep me", await File.ReadAllTextAsync(existing));
        Assert.Equal(source, await File.ReadAllBytesAsync(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a\ta\n1\t2")]
    [InlineData("a\t \n1\t2")]
    [InlineData("a\tb\n1")]
    [InlineData("a\nb\tc")]
    [InlineData("a\nb\n\"unterminated")]
    public async Task InvalidTsvLeavesNoOutput(string source) =>
        await Reject(TsvAction, "bad.tsv", source);

    [Fact]
    public void TsvWithOnlyHeadersProducesAnEmptyArray() =>
        Assert.Equal("[]\n", Handlers.RenderTsvAsJson("left\tright\r\n", default));

    [Fact]
    public async Task JsonLinesUsesFirstSeenColumnsAndExactScalarText()
    {
        using var dir = new TestDir();
        const string jsonl =
            "{\"id\":123456789012345678901234567890,\"text\":\"caf\u00e9, \u732b\\n\\\"x\\\"\",\"optional\":null}\r\n" +
            " \t\n{\"flag\":false,\"id\":1.2300e+04,\"text\":\"0012\"}\n{\"flag\":true,\"text\":\"=1+1\"}";
        byte[] source = [.. new UTF8Encoding(true).GetPreamble(), .. Encoding.UTF8.GetBytes(jsonl)];
        var input = dir.File("events.jsonl", source);
        var existing = dir.File("events.csv", "keep me"u8.ToArray());
        var result = await Run(JsonlAction, input);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        var path = Output(result);
        Assert.Equal(Path.Combine(dir.Path, "events_2.csv"), path);
        Assert.Equal("id,text,optional,flag\r\n123456789012345678901234567890,\"caf\u00e9, \u732b\n\"\"x\"\"\",,\r\n1.2300e+04,0012,,false\r\n,=1+1,,true\r\n",
            await File.ReadAllTextAsync(path));
        Assert.Equal("keep me", await File.ReadAllTextAsync(existing));
        Assert.Equal(source, await File.ReadAllBytesAsync(input));
    }

    [Theory]
    [InlineData("{\"ok\":1}\n{\"ok\":")]
    [InlineData("{\"ok\":1}\n{\"a\":1,\"\\u0061\":2}")]
    [InlineData("{\"ok\":1}\n{\"nested\":{\"x\":1,\"x\":2}}")]
    [InlineData("{\"ok\":1}\n{\"nested\":[]}")]
    [InlineData("{\"ok\":1}\n42")]
    [InlineData("{\"ok\":1}\n{\"bad\":\"\\uD800\"}")]
    [InlineData("{}\n \t")]
    public async Task InvalidOrNonScalarJsonLinesLeavesNoOutput(string source) =>
        await Reject(JsonlAction, "bad.jsonl", source);

    [Fact]
    public void LaterJsonLinesColumnsCannotInflateCsvPastCellLimit()
    {
        var lines = string.Concat(Enumerable.Repeat("{\"value\":1}\n", 1000));
        var extra = Enumerable.Range(1, 1000).Select(i => $"\"c{i}\":0");
        Assert.Throws<ToolException>(() =>
            Handlers.RenderJsonlAsCsv(lines + "{" + string.Join(',', extra) + "}", default));
    }

    [Fact]
    public void TabularConversionsHonorCancellationBeforeWork()
    {
        var canceled = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => Handlers.RenderJsonlAsCsv("", canceled));
        Assert.Throws<OperationCanceledException>(() => Handlers.RenderTsvAsJson("", canceled));
    }

    [Fact]
    public async Task MixedSelectionFiltersToCorrectInputsThroughAutomation()
    {
        using var dir = new TestDir();
        var tsv = dir.File("inventory.tsv", "id\n123"u8.ToArray());
        var jsonl = dir.File("events.jsonl", "{\"id\":1}"u8.ToArray());
        var txt = dir.File("notes.txt", "keep me"u8.ToArray());
        var result = await Run(TsvAction, tsv, jsonl, txt);
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        Assert.Equal(Path.Combine(dir.Path, "inventory.json"), Output(result));
        var jsonlResult = await Run(JsonlAction, tsv, jsonl, txt);
        Assert.True(jsonlResult["ok"]!.GetValue<bool>(), jsonlResult.ToJsonString());
        Assert.Equal(Path.Combine(dir.Path, "events.csv"), Output(jsonlResult));
    }

    static Task<JsonObject> Run(string id, params string[] paths) =>
        Automation.RunAsync(new(id, paths, new Dictionary<string, string>(), null), new Settings(), null, default);

    static string Output(JsonObject result) =>
        Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();

    static async Task Reject(string id, string name, string source)
    {
        using var dir = new TestDir();
        byte[] bytes = Encoding.UTF8.GetBytes(source);
        var input = dir.File(name, bytes);
        var result = await Run(id, input);
        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Empty(result["outputs"]!.AsArray());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(input));
        Assert.Single(Directory.GetFiles(dir.Path));
    }
}
