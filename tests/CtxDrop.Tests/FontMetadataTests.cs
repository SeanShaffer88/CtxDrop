using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CtxDrop.Core;

namespace CtxDrop.Tests;

public class FontMetadataTests
{
    const string Id = "file.font.metadata";

    static void U16(Span<byte> buffer, int position, int value) =>
        BinaryPrimitives.WriteUInt16BigEndian(buffer[position..], (ushort)value);

    static void U32(Span<byte> buffer, int position, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(buffer[position..], value);

    static byte[] Font(bool otf = false)
    {
        // Synthetic name-table fixture only: no renderer, no glyph programs or real font assets.
        (int Id, string Value)[] entries =
        [
            (1, "Legacy family"), (2, "Legacy style"), (16, "Fixture Éclipse"),
            (17, "Semibold"), (0, "Omitted notice"), (8, "Omitted vendor"),
        ];
        const int start = 28;
        int storage = 6 + 12 * entries.Length;
        var bytes = new byte[start + storage + entries.Sum(e => Encoding.BigEndianUnicode.GetByteCount(e.Value))];
        U32(bytes, 0, otf ? 0x4F54544Fu : 0x00010000u);
        U16(bytes, 4, 1);
        "name"u8.CopyTo(bytes.AsSpan(12));
        U32(bytes, 20, start);
        U32(bytes, 24, (uint)bytes.Length - start);
        U16(bytes, start + 2, entries.Length);
        U16(bytes, start + 4, storage);
        int offset = 0;
        for (int i = 0; i < entries.Length; i++)
        {
            var (id, value) = entries[i];
            int r = start + 6 + 12 * i;
            U16(bytes, r, 3);
            U16(bytes, r + 2, 1);
            U16(bytes, r + 4, 0x0409);
            U16(bytes, r + 6, id);
            int n = Encoding.BigEndianUnicode.GetBytes(value.AsSpan(), bytes.AsSpan(start + storage + offset));
            U16(bytes, r + 8, n);
            U16(bytes, r + 10, offset);
            offset += n;
        }
        return bytes;
    }

    static bool HasAction(string path) => Automation.ListActions([path], Make.Settings())["actions"]!.AsArray()
        .Any(action => (string?)action!["id"] == Id);

    [Fact]
    public void Context_filters_mismatched_and_malformed_fonts()
    {
        using var d = new TestDir();
        string ttf = d.File("fixture.TTF", Font());
        string otf = d.File("fixture.otf", Font(true));
        string bad = d.File("bad.ttf", Font(true));
        var items = PathIngest.Ingest([ttf, otf, bad], 10).Items;
        foreach (var item in items) Detector.Classify(item);
        var evidence = MenuContentEvidence.Inspect(items);
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == Id);
        Assert.Equal(new[] { ttf, otf }, MenuContentEvidence.Targets(action, items, evidence).Select(i => i.Path));
        Assert.True(HasAction(ttf));
        Assert.True(HasAction(otf));
        Assert.False(HasAction(bad));
    }

    [Theory]
    [InlineData(4, 65535)]  // table directory count cap
    [InlineData(22, 9999)]  // font table offset beyond file
    [InlineData(26, 65535)] // font table length beyond file
    [InlineData(28, 1)]     // format 1 without language tag count
    [InlineData(30, 65535)] // name record count cap
    [InlineData(32, 5)]     // storage overlaps name directory
    [InlineData(44, 65535)] // string offset beyond table
    public void Unsafe_layout_is_hidden(int position, int value)
    {
        using var d = new TestDir();
        var bytes = Font();
        U16(bytes, position, value);
        Assert.False(HasAction(d.File("bad.ttf", bytes)));
    }

    [Fact]
    public async Task Cli_and_mcp_export_only_font_names_and_keep_source_unchanged()
    {
        using var d = new TestDir();
        var input = Font();
        string ttf = d.File("font.ttf", input);
        string existing = d.File("font_font.json", "existing");
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int code = await Cli.RunAsync(["run", Id, "--json", ttf], stdout, stderr, () => (Make.Settings(), null));
        Assert.True(code == 0, stderr.ToString());
        string output = (string?)Assert.Single(JsonNode.Parse(stdout.ToString())!["outputs"]!.AsArray()) ?? "";
        Assert.NotEqual(existing, output);
        Assert.Equal("existing", File.ReadAllText(existing));
        CheckReport(output, "ttf");
        Assert.Equal(input, File.ReadAllBytes(ttf));

        var otfBytes = Font(true);
        string otf = d.File("second.otf", otfBytes);
        var response = await McpServer.HandleAsync("tools/call", new JsonObject
        {
            ["name"] = "ctxdrop_run_action",
            ["arguments"] = new JsonObject { ["action"] = Id, ["paths"] = new JsonArray(otf) },
        }, Make.Settings(), CancellationToken.None);
        Assert.False((bool?)response["isError"] ?? false, response.ToJsonString());
        CheckReport(Path.Combine(d.Path, "second_font.json"), "otf");
        Assert.Equal(otfBytes, File.ReadAllBytes(otf));
    }

    [Fact]
    public async Task Stale_detection_does_not_bypass_source_validation()
    {
        using var d = new TestDir();
        string path = d.File("replaced.ttf", Font());
        var item = Make.Item(path, d.Path);
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == Id);
        Assert.Single(action.Targets([item]));
        File.WriteAllBytes(path, "ttcf"u8.ToArray());
        var result = await new JobRunner(1).RunAsync(action, [item], Make.NoParams, Make.Settings(),
            new Tools(null), new Recorder(), CancellationToken.None);
        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Empty(result.Outputs);
        Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(d.Path)));
    }

    static void CheckReport(string path, string format)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var report = json.RootElement;
        Assert.Equal(4, report.EnumerateObject().Count());
        Assert.Equal("ctxdrop.font-metadata/1", report.GetProperty("schema").GetString());
        Assert.Equal(format, report.GetProperty("format").GetString());
        Assert.Equal("Fixture Éclipse", report.GetProperty("family").GetString());
        Assert.Equal("Semibold", report.GetProperty("style").GetString());
    }
}
