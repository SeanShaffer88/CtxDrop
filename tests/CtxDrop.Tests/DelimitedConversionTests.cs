using System.Text;

namespace CtxDrop.Tests;

public sealed class DelimitedConversionTests
{
    [Fact]
    public async Task CsvAndTsvRoundTripValuesWithoutOverwriting()
    {
        using var dir = new TestDir();
        const string original = "id,note,text,empty\r\n0012,\"a,b\",\"run\t\"\"quotes\"\"\r\nagain\",\r\n,=1+1,,\r\n";
        byte[] source = Encoding.UTF8.GetBytes(original);
        var csv = dir.File("table.csv", source);
        var occupied = dir.File("table.tsv", "do not replace"u8.ToArray());
        var tsvResult = await Run("text.csv.tsv", csv);
        Assert.True(tsvResult["ok"]!.GetValue<bool>(), tsvResult.ToJsonString());
        var tsv = Output(tsvResult);
        Assert.Equal(Path.Combine(dir.Path, "table_2.tsv"), tsv);
        Assert.Equal("id\tnote\ttext\tempty\n0012\ta,b\t\"run\t\"\"quotes\"\"\r\nagain\"\t\n\t=1+1\t\t\n",
            await File.ReadAllTextAsync(tsv));
        Assert.Equal("do not replace", await File.ReadAllTextAsync(occupied));
        Assert.Equal(source, await File.ReadAllBytesAsync(csv));
        var csvResult = await Run("text.tsv.csv", tsv);
        Assert.True(csvResult["ok"]!.GetValue<bool>(), csvResult.ToJsonString());
        Assert.Equal(original, await File.ReadAllTextAsync(Output(csvResult)));
    }

    [Theory]
    [InlineData("a,,", "a\t\t\n")]
    [InlineData("a\r\n\r\nb", "a\n\nb\n")]
    [InlineData("\"\"", "\n")]
    [InlineData("", "")]
    public void EmptyFieldsAndRecordsArePreserved(string input, string expected)
    {
        Assert.Equal(expected, Handlers.RewriteDelimited(input, ',', '\t', "\n", default));
    }

    [Fact]
    public async Task TsvReadsBomMarkedUtf16AndQuotesCommasInCsv()
    {
        using var dir = new TestDir();
        var encoding = new UnicodeEncoding(true, true, true);
        byte[] tsv = [.. encoding.GetPreamble(), .. encoding.GetBytes("0003\tcafé, α\t\"quoted\tcell\"")];
        var result = await Run("text.tsv.csv", dir.File("numbers.tsv", tsv));
        Assert.True(result["ok"]!.GetValue<bool>(), result.ToJsonString());
        Assert.Equal("0003,\"café, α\",\"quoted\tcell\"\r\n", await File.ReadAllTextAsync(Output(result)));
    }

    [Theory]
    [InlineData("\"unterminated")]
    [InlineData("bare\"quote")]
    [InlineData("\"quoted\"junk")]
    [InlineData("\"quoted\" ")]
    public async Task MalformedCsvFailsWithoutPublishing(string input)
    {
        using var dir = new TestDir();
        byte[] original = Encoding.UTF8.GetBytes(input);
        var csv = dir.File("bad.csv", original);
        var result = await Run("text.csv.tsv", csv);
        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Empty(result["outputs"]!.AsArray());
        Assert.Equal(original, await File.ReadAllBytesAsync(csv));
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public async Task InvalidUtf8IsNotPublished()
    {
        using var dir = new TestDir();
        var input = dir.File("broken.tsv", [0xc3, 0x28]);
        var result = await Run("text.tsv.csv", input);
        Assert.False(result["ok"]!.GetValue<bool>());
        Assert.Empty(result["outputs"]!.AsArray());
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void ActionsRequireTheMatchingExtensionAndBoundedReadableInput()
    {
        var actions = ActionRegistry.Create(new Settings()).Where(a => a.Id is "text.csv.tsv" or "text.tsv.csv").ToArray();
        Assert.Equal(2, actions.Length);
        InputItem Item(string name, long bytes) => new()
        {
            Path = Path.Combine(Path.GetTempPath(), name), BaseDir = Path.GetTempPath(), Kind = FileKind.Text, Size = bytes,
        };
        Assert.True(actions.Single(a => a.Id == "text.csv.tsv").Accepts(Item("origin.CSV", 12)));
        Assert.False(actions.Single(a => a.Id == "text.csv.tsv").Accepts(Item("origin.tsv", 12)));
        Assert.False(actions.Single(a => a.Id == "text.tsv.csv").Accepts(Item("large.tsv", 4L * 1024 * 1024 + 1)));
        Assert.False(actions.Single(a => a.Id == "text.tsv.csv").Accepts(Item("notes.txt", 12)));
    }

    [Fact]
    public void ConversionHonorsCancellation() =>
        Assert.Throws<OperationCanceledException>(() =>
            Handlers.RewriteDelimited("a,b", ',', '\t', "\n", new CancellationToken(true)));


    [Fact]
    public void SharedRowsPreserveExactValuesAndRaggedRecords()
    {
        var rows = Handlers.ParseDelimitedRows("0012,\"a,b\",\"first\r\nsecond\",\r\n\rsolo\n", ',', default);
        Assert.Equal(3, rows.Count);
        Assert.Equal(new[] { "0012", "a,b", "first\r\nsecond", "" }, rows[0]);
        Assert.Equal(new[] { "" }, rows[1]);
        Assert.Equal(new[] { "solo" }, rows[2]);
        string rendered = Handlers.RenderDelimitedRows(rows, '\t', "\n", default);
        Assert.Equal("0012\ta,b\t\"first\r\nsecond\"\t\n\nsolo\n", rendered);
        var restored = Handlers.ParseDelimitedRows(rendered, '\t', default);
        for (int i = 0; i < rows.Count; i++) Assert.Equal(rows[i], restored[i]);
    }

    [Fact]
    public void SharedRowsRejectOversizedTablesAndUtf8Output()
    {
        Assert.Throws<ToolException>(() => Handlers.ParseDelimitedRows(new string('\n', Handlers.DelimitedMaxRows + 1), ',', default));
        Assert.Throws<ToolException>(() => Handlers.ParseDelimitedRows(new string(',', Handlers.DelimitedMaxColumns), ',', default));
        string row = new string(',', 999) + "\n";
        Assert.Throws<ToolException>(() => Handlers.ParseDelimitedRows(string.Concat(Enumerable.Repeat(row, 1001)), ',', default));
        IReadOnlyList<string>[] big = [new[] { new string('\u0800', Handlers.DelimitedMaxOutputBytes / 3 + 1) }];
        Assert.Throws<ToolException>(() => Handlers.RenderDelimitedRows(big, ',', "\r\n", default));
    }

    [Fact]
    public void SharedRowsRejectInvalidValueShapesAndHonorCancellation()
    {
        Assert.Throws<ToolException>(() => Handlers.RenderDelimitedRows([Array.Empty<string>()], ',', "\r\n", default));
        Assert.Throws<ToolException>(() => Handlers.RenderDelimitedRows([new[] { "a\0b" }], ',', "\r\n", default));
        var canceled = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => Handlers.ParseDelimitedRows("", ',', canceled));
        Assert.Throws<OperationCanceledException>(() => Handlers.RenderDelimitedRows([], ',', "\r\n", canceled));
    }


    static Task<System.Text.Json.Nodes.JsonObject> Run(string action, string path) =>
        Automation.RunAsync(new(action, [path], new Dictionary<string, string>(), null), new Settings(), null, default);

    static string Output(System.Text.Json.Nodes.JsonObject result) =>
        Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
}
