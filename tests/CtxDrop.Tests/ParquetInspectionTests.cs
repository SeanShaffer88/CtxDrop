using System.Buffers.Binary;
using System.Text.Json.Nodes;
using CtxDrop.Core;
using Parquet;
using Parquet.Schema;
using Xunit;

namespace CtxDrop.Tests;

public sealed class ParquetInspectionTests
{
    internal const string Id = "data.parquet.inspect";
    internal const string NonReportValue = "unique synthetic row value - do not export";

    internal static async Task<string> WriteFixture(TestDir dir)
    {
        string path = Path.Combine(dir.Path, "table.PARQUET");
        var label = new DataField<string>("label");
        var amount = new DataField<int?>("amount");
        await using var output = File.Create(path);
        await using var writer = await ParquetWriter.CreateAsync(new ParquetSchema(label, amount), output);
        using (var group = writer.CreateRowGroup())
        {
            await group.WriteAsync(label, new[] { NonReportValue, "second" });
            await group.WriteAsync<int>(amount, new ReadOnlyMemory<int?>(new int?[] { 17, null }));
        }
        using (var group = writer.CreateRowGroup())
        {
            await group.WriteAsync(label, new[] { "third" });
            await group.WriteAsync<int>(amount, new ReadOnlyMemory<int?>(new int?[] { 71 }));
        }
        return path;
    }

    internal static void AssertReport(string json)
    {
        Assert.DoesNotContain(NonReportValue, json);
        var report = JsonNode.Parse(json)!;
        Assert.Equal("ctxdrop.parquet-metadata/1", (string?)report["schema"]);
        Assert.Equal(3, (long?)report["row_count"]);
        Assert.Equal(2, (int?)report["row_group_count"]);
        var columns = report["columns"]!.AsArray();
        Assert.Equal(2, columns.Count);
        Assert.Equal("label", (string?)columns[0]!["path"]![0]);
        Assert.Equal("BYTE_ARRAY", (string?)columns[0]!["physical_type"]);
        Assert.Equal("amount", (string?)columns[1]!["path"]![0]);
        Assert.Equal("INT32", (string?)columns[1]!["physical_type"]);
        Assert.Equal("OPTIONAL", (string?)columns[1]!["repetition"]);
    }

    [Fact]
    public async Task CLI_and_Inspect_menu_select_only_the_eligible_input_and_leave_files_intact()
    {
        using var dir = new TestDir();
        var good = await WriteFixture(dir);
        var bytes = await File.ReadAllBytesAsync(good);
        var wrongExtension = dir.File("table.bin", bytes);
        var wrongMagic = dir.File("not-a-table.parquet", "not actually parquet"u8.ToArray());
        var existing = dir.File("table_parquet_metadata.json", "keep existing report"u8.ToArray());
        string[] selection = [good, wrongExtension, wrongMagic];
        var settings = new Settings();
        var (items, _, _) = Automation.Inspect(selection, settings);
        var menu = ActionMenuTree.Build(ActionRegistry.Create(settings), items, MenuContentEvidence.Inspect(items), search: "parquet");
        var inspect = Assert.Single(menu.OfType<ActionMenuBranch>(), a => a.Id == "inspect");
        var leaf = Assert.Single(inspect.Children.OfType<ActionMenuLeaf>(), a => a.Action.Id == Id);
        Assert.True(leaf.Enabled);
        Assert.Equal(good, Assert.Single(leaf.Targets).Path);
        using var listed = new StringWriter();
        using var errors = new StringWriter();
        Assert.Equal(0, await Cli.RunAsync(["actions", "--json", .. selection], listed, errors, () => (settings, null)));
        var actions = JsonNode.Parse(listed.ToString())!["actions"]!.AsArray();
        var action = Assert.Single(actions, a => (string?)a?["id"] == Id);
        Assert.Equal(good, (string?)Assert.Single(action!["applies_to"]!.AsArray()));

        using var output = new StringWriter();
        Assert.Equal(0, await Cli.RunAsync(["run", Id, "--out-dir", dir.Path, "--json", .. selection], output, errors, () => (settings, null)));
        var result = JsonNode.Parse(output.ToString())!;
        var report = (string)Assert.Single(result["outputs"]!.AsArray())!;
        Assert.Equal(Path.Combine(dir.Path, "table_parquet_metadata_2.json"), report);
        AssertReport(await File.ReadAllTextAsync(report));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(good));
        Assert.Equal("keep existing report", await File.ReadAllTextAsync(existing));
    }

    [Fact]
    public async Task Metadata_only_file_is_enough_and_cancelled_inspection_writes_nothing()
    {
        using var dir = new TestDir();
        var original = await File.ReadAllBytesAsync(await WriteFixture(dir));
        int footer = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(original.Length - 8, 4));
        var path = dir.File("footer-only.parquet", [.. original[..4], .. original[(original.Length - footer - 8)..]]);
        var (items, _, _) = Automation.Inspect([path], new Settings());
        var item = Assert.Single(items);
        AssertReport((await ParquetInspection.ReadAsync(item, CancellationToken.None)).ToJsonString());
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ParquetInspection.ReadAsync(item, cancelled.Token));
        Assert.False(File.Exists(Path.Combine(dir.Path, "footer-only_parquet_metadata.json")));
    }

    [Theory]
    [InlineData("wrong-ending")]
    [InlineData("outside-file")]
    [InlineData("over-limit")]
    [InlineData("zero")]
    public async Task Malformed_footer_fails_without_publishing_or_changing_source(string fault)
    {
        using var dir = new TestDir();
        var path = await WriteFixture(dir);
        var corrupt = await File.ReadAllBytesAsync(path);
        int lengthAt = corrupt.Length - 8;
        if (fault == "wrong-ending") corrupt[^1] = (byte)'Z';
        else
        {
            int alteredLength = fault switch
            {
                "outside-file" => corrupt.Length, "over-limit" => ParquetInspection.MaxFooterBytes + 1,
                _ => 0,
            };
            BinaryPrimitives.WriteInt32LittleEndian(corrupt.AsSpan(lengthAt, 4), alteredLength);
            if (fault == "over-limit")
                corrupt = [.. corrupt[..lengthAt], .. new byte[alteredLength], .. corrupt[lengthAt..]];
        }
        await File.WriteAllBytesAsync(path, corrupt);

        using var output = new StringWriter();
        using var errors = new StringWriter();
        var settings = new Settings();
        Assert.NotEqual(0, await Cli.RunAsync(["run", Id, "--out-dir", dir.Path, "--json", path], output, errors, () => (settings, null)));
        Assert.Empty(Directory.EnumerateFiles(dir.Path, "*_parquet_metadata*"));
        Assert.Equal(corrupt, await File.ReadAllBytesAsync(path));
    }
}
