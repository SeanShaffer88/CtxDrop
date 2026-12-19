using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CtxDrop.Core;

namespace CtxDrop.Tests;

public class ShortcutMetadataTests
{
    const string UrlAction = "file.url.metadata", LinkAction = "file.lnk.metadata";

    static byte[] LinkBytes()
    {
        // Local synthetic header; the body is intentionally generic bytes, never an executable target.
        byte[] body = Encoding.UTF8.GetBytes(@"\\fixture.invalid\private-share\hidden-target.exe --hidden-argument");
        byte[] bytes = new byte[76 + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 76);
        new Guid("00021401-0000-0000-c000-000000000046").ToByteArray().CopyTo(bytes, 4);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), 0xA1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(24), 0x20);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(52), 123);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(60), 3);
        body.CopyTo(bytes, 76);
        return bytes;
    }

    static bool HasAction(string path, string id) => Automation.ListActions([path], new Settings())["actions"]!
        .AsArray().Any(action => (string?)action!["id"] == id);

    [Theory]
    [InlineData("[InternetShortcut]\r\nURL=fixture-scheme:fixture\r\n", true)]
    [InlineData("[InternetShortcut]\r\nURL=https://fixture.invalid\r\nURL=https://other.invalid\r\n", false)]
    [InlineData("[NotShortcut]\r\nURL=https://fixture.invalid\r\n", false)]
    [InlineData("[InternetShortcut]\r\nURL=nowhere\r\n", false)]
    [InlineData("[InternetShortcut]\r\nURL=https://fixture.invalid/a\\b\r\n", false)]
    [InlineData("[InternetShortcut]\r\nURL=https://fixture.invalid\0\r\n", false)]
    [InlineData("[InternetShortcut]\r\nIconFile=fixture.ico\r\n", false)]
    public void Url_actions_require_bounded_valid_internet_shortcut(string text, bool offered)
    {
        using var dir = new TestDir();
        var textFile = dir.File("fixture.txt", Encoding.UTF8.GetBytes(text));
        var url = dir.File("fixture.URL", Encoding.UTF8.GetBytes(text));
        Assert.False(HasAction(textFile, UrlAction));
        Assert.Equal(offered, HasAction(url, UrlAction));
        Assert.False(HasAction(url, LinkAction));
    }

    [Fact]
    public void Menu_also_requires_shortcut_evidence()
    {
        using var dir = new TestDir();
        string url = dir.File("ok.url", "[InternetShortcut]\nURL=https://fixture.invalid\n"u8.ToArray());
        string link = dir.File("ok.lnk", LinkBytes());
        string bad = dir.File("bad.lnk", [0x4C, 0, 0, 0]);
        var files = PathIngest.Ingest([url, link, bad], 10).Items;
        foreach (var item in files) Detector.Classify(item);
        var evidence = MenuContentEvidence.Inspect(files);
        var registry = ActionRegistry.Create(new Settings());
        Assert.Equal(url, Assert.Single(MenuContentEvidence.Targets(registry.Single(a => a.Id == UrlAction), files, evidence)).Path);
        Assert.Equal(link, Assert.Single(MenuContentEvidence.Targets(registry.Single(a => a.Id == LinkAction), files, evidence)).Path);
    }

    [Fact]
    public void Invalid_shell_link_sizes_identifiers_and_reserved_fields_are_hidden()
    {
        using var dir = new TestDir();
        var good = LinkBytes();
        var swapped = dir.File("renamed.url", good);
        Assert.False(HasAction(swapped, UrlAction));
        Assert.False(HasAction(swapped, LinkAction));
        Assert.False(HasAction(dir.File("truncated.lnk", good[..75]), LinkAction));
        Assert.False(HasAction(dir.File("missing-body.lnk", good[..76]), LinkAction));
        foreach (var offset in new[] { 0, 4, 66 })
        {
            byte[] bad = (byte[])good.Clone();
            bad[offset] ^= 1;
            Assert.False(HasAction(dir.File($"bad-{offset}.lnk", bad), LinkAction));
        }
        var overlong = "[InternetShortcut]\nURL=https://fixture.invalid\n;" + new string('x', 4096);
        Assert.False(HasAction(dir.File("oversize.url", Encoding.UTF8.GetBytes(overlong)), UrlAction));
    }

    [Fact]
    public async Task Cli_report_redacts_every_url_component_but_the_scheme_and_preserves_existing_files()
    {
        using var dir = new TestDir();
        var ini = "[InternetShortcut]\nURL=https://SECRET-USER:SECRET-PASS@secret-host.invalid/secret-path?token=secret-query#secret-frag\n"
            + "IconFile=\\\\secret-icon.invalid\\hidden.ico\n";
        byte[] bytes = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(ini)];
        string path = dir.File("fixture.url", bytes);
        string existing = dir.File("fixture_shortcut.json", "keep me"u8.ToArray());
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int code = await Cli.RunAsync(["run", UrlAction, "--json", path], stdout, stderr, () => (new Settings(), null));
        Assert.True(code == 0, stderr.ToString());
        var output = (string?)Assert.Single(JsonNode.Parse(stdout.ToString())!["outputs"]!.AsArray());
        Assert.NotNull(output);
        Assert.NotEqual(existing, output);
        string report = File.ReadAllText(output);
        Assert.DoesNotContain("secret", report, StringComparison.OrdinalIgnoreCase);
        using var metadata = JsonDocument.Parse(report);
        Assert.Equal("https", metadata.RootElement.GetProperty("scheme").GetString());
        Assert.True(metadata.RootElement.GetProperty("origin_omitted").GetBoolean());
        Assert.True(metadata.RootElement.GetProperty("other_fields_omitted").GetBoolean());
        Assert.Equal("keep me", File.ReadAllText(existing));
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Mcp_reports_only_the_link_header()
    {
        using var dir = new TestDir();
        byte[] bytes = LinkBytes();
        string path = dir.File("fixture.lnk", bytes);
        var response = await McpServer.HandleAsync("tools/call", new JsonObject
        {
            ["name"] = "ctxdrop_run_action",
            ["arguments"] = new JsonObject { ["action"] = LinkAction, ["paths"] = new JsonArray(path) },
        }, new Settings(), CancellationToken.None);
        Assert.False((bool?)response["isError"] ?? false, response.ToJsonString());
        string report = File.ReadAllText(Path.Combine(dir.Path, "fixture_shortcut.json"));
        Assert.DoesNotContain("hidden-", report, StringComparison.Ordinal);
        Assert.DoesNotContain("fixture.invalid", report, StringComparison.Ordinal);
        using var metadata = JsonDocument.Parse(report);
        Assert.Equal("0x000000A1", metadata.RootElement.GetProperty("link_flags").GetString());
        Assert.Equal(123, metadata.RootElement.GetProperty("stored_target_size_hint").GetInt32());
        Assert.True(metadata.RootElement.GetProperty("body_omitted").GetBoolean());
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Wrong_contents_leave_no_report_or_temporary_output()
    {
        using var dir = new TestDir();
        string input = dir.File("fake.lnk", "wrong"u8.ToArray());
        var code = await Cli.RunAsync(["run", LinkAction, "--json", input], new StringWriter(), new StringWriter(),
            () => (new Settings(), null));
        Assert.NotEqual(0, code);
        Assert.Equal(input, Assert.Single(Directory.EnumerateFileSystemEntries(dir.Path)));
    }

    [Fact]
    public async Task Execution_revalidates_when_detected_shortcut_is_replaced()
    {
        using var dir = new TestDir();
        string input = dir.File("changed.lnk", LinkBytes());
        var item = Make.Item(input, dir.Path);
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == LinkAction);
        Assert.Single(action.Targets([item]));
        File.WriteAllText(input, "replaced after detection");
        var result = await new JobRunner(1).RunAsync(action, [item], Make.NoParams, Make.Settings(),
            new Tools(null), new Recorder(), CancellationToken.None);
        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Empty(result.Outputs);
        Assert.Equal(input, Assert.Single(Directory.GetFileSystemEntries(dir.Path)));
    }

}
