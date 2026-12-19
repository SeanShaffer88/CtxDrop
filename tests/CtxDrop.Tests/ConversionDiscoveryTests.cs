using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class ConversionDiscoveryTests
{
    [Fact]
    public async Task Cli_lists_direct_routes_then_plans_and_runs_only_the_chosen_action()
    {
        using var dir = new TestDir();
        string input = dir.File("literal.txt", "Café <b>&\t\r\n"u8.ToArray());
        string existing = dir.File("literal.html", "keep this"u8.ToArray());
        var settings = Make.Settings();
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        Assert.Equal(0, await Cli.RunAsync(["actions", "--json", input], stdout, stderr, () => (settings, null)));
        var listing = JsonNode.Parse(stdout.ToString())!;
        var discovery = listing["conversion_discovery"]!;
        Assert.Equal("ctxdrop.conversions/1", (string?)discovery["schema"]);
        Assert.Equal(1, (int?)discovery["max_hops"]);
        var checkedInput = Assert.Single(discovery["inputs"]!.AsArray())!;
        Assert.Equal("validated", (string?)checkedInput["evidence"]);
        var routes = checkedInput["routes"]!.AsArray();
        Assert.Equal(PlainTextPdf.IsAvailable ? ["text.txt.html", "text.txt.md", "text.txt.pdf"] :
            new[] { "text.txt.html", "text.txt.md" }, routes.Select(r => (string?)r!["action"]));
        var html = routes[0]!;
        Assert.Equal("literal_text_wrapped", (string?)html["fidelity"]);
        Assert.Equal("text/html", (string?)html["mime_type"]);
        Assert.True((bool?)html["revalidate_on_run"]);
        Assert.Contains(listing["actions"]!.AsArray(), a => (string?)a!["id"] == "text.txt.rtf");
        Assert.Equal(2, Directory.GetFileSystemEntries(dir.Path).Length);

        string action = (string)html["action"]!;
        var plan = Automation.Plan(new(action, [input], new Dictionary<string, string>(), null),
            settings, CancellationToken.None);
        string expected = Path.Combine(dir.Path, "literal_2.html");
        Assert.Equal(expected, (string?)Assert.Single(plan["groups"]!.AsArray())!["example_output"]);
        Assert.Equal(2, Directory.GetFileSystemEntries(dir.Path).Length);

        var run = await Automation.RunAsync(new(action, [input], new Dictionary<string, string>(), null),
            settings, null, CancellationToken.None);
        Assert.Equal(expected, (string?)Assert.Single(run["outputs"]!.AsArray()));
        Assert.Contains("&lt;b&gt;&amp;", File.ReadAllText(expected));
        Assert.Equal("keep this", File.ReadAllText(existing));
        Assert.Equal("Café <b>&\t\r\n", File.ReadAllText(input));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.partial*"));
    }

    [Fact]
    public void Csv_tsv_validation_is_directional_and_distinguishes_unknown_and_malformed()
    {
        using var dir = new TestDir();
        var csv = dir.File("synthetic.csv", "a,b\r\n1,\"with, comma\"\r\n"u8.ToArray());
        var tsv = dir.File("synthetic.tsv", "a\tb\n1\t2\n"u8.ToArray());
        var malformed = dir.File("bad.csv", "a,\"unfinished"u8.ToArray());
        var empty = dir.File("empty.tsv", []);
        var binary = dir.File("renamed.txt", [137, 80, 78, 71, 13, 10, 26, 10]);
        var large = dir.File("larger.txt", new byte[65537]);
        var oversize = dir.File("too-big.txt", new byte[4 * 1024 * 1024 + 1]);
        var listing = Automation.ListActions([csv, tsv, malformed, empty, binary, large, oversize], Make.Settings());
        var items = listing["conversion_discovery"]!["inputs"]!.AsArray()
            .ToDictionary(i => (string)i!["path"]!);
        Assert.Equal("text.csv.tsv", (string?)Assert.Single(items[csv]!["routes"]!.AsArray())!["action"]);
        Assert.Equal("text.tsv.csv", (string?)Assert.Single(items[tsv]!["routes"]!.AsArray())!["action"]);
        foreach (var name in new[] { malformed, empty, binary, oversize })
        {
            Assert.Equal("rejected", (string?)items[name]!["evidence"]);
            Assert.Empty(items[name]!["routes"]!.AsArray());
        }
        Assert.Equal("unverified", (string?)items[large]!["evidence"]);
        Assert.Empty(items[large]!["routes"]!.AsArray());
        Assert.Equal(7, Directory.GetFileSystemEntries(dir.Path).Length);
    }

    [Fact]
    public void Missing_pdf_font_is_not_an_available_route_and_unsafe_inputs_are_not_opened()
    {
        using var dir = new TestDir();
        string input = dir.File("literal.txt", "abc"u8.ToArray());
        var native = new InputItem { Path = input, BaseDir = dir.Path, Size = 3, Kind = FileKind.Text, Format = "text" };
        var cloud = new InputItem { Path = Path.Combine(dir.Path, "cloud.txt"), BaseDir = dir.Path,
            Size = 3, Kind = FileKind.Text, Format = "text", CloudOnly = true };
        var locked = new InputItem { Path = Path.Combine(dir.Path, "locked.csv"), BaseDir = dir.Path,
            Size = 3, Kind = FileKind.Text, Format = "text", Readable = false };
        var catalog = ConversionCatalog.Discover([native, cloud, locked], Automation.RunnableActions(Make.Settings()),
            CancellationToken.None, pdfFontAvailable: false);
        var items = catalog["inputs"]!.AsArray();
        Assert.DoesNotContain(items[0]!["routes"]!.AsArray(), r => (string?)r!["target"] == "pdf");
        var pdf = Assert.Single(items[0]!["unavailable_routes"]!.AsArray())!;
        Assert.Equal("windows_courier_new", (string?)pdf["requirement"]);
        Assert.False((bool?)pdf["available"]);
        Assert.All(items.Skip(1), item =>
        {
            Assert.Equal("unavailable", (string?)item!["evidence"]);
            Assert.Empty(item["routes"]!.AsArray());
        });
        Assert.Single(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public async Task Mcp_list_actions_has_the_same_discovery_field()
    {
        using var dir = new TestDir();
        var input = dir.File("table.csv", "name,value\r\nA,001\r\n"u8.ToArray());
        var settings = Make.Settings();
        var result = await McpServer.HandleAsync("tools/call", new JsonObject
        {
            ["name"] = "ctxdrop_list_actions",
            ["arguments"] = new JsonObject { ["paths"] = new JsonArray(input) },
        }, settings, CancellationToken.None);
        Assert.False((bool?)result["isError"]);
        var fromMcp = result["structuredContent"]!["conversion_discovery"];
        var expected = Automation.ListActions([input], settings)["conversion_discovery"];
        Assert.True(JsonNode.DeepEquals(expected, fromMcp));
        Assert.Single(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public void Discovery_respects_cancellation_and_does_not_change_unfiltered_list()
    {
        var settings = Make.Settings();
        Assert.False(Automation.ListActions([], settings).ContainsKey("conversion_discovery"));
        using var dir = new TestDir();
        var input = dir.File("cancel.txt", "abc"u8.ToArray());
        Assert.Throws<OperationCanceledException>(() => Automation.ListActions([input], settings, new(true)));
        Assert.Single(Directory.GetFileSystemEntries(dir.Path));
    }
}
