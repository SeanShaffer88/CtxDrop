using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class NativeConversionPivotTests
{
    const string Route = "text.yaml.toml.via-json";

    [Fact]
    public async Task Discovers_and_runs_the_exact_native_pair_without_writing_the_intermediate()
    {
        using var dir = new TestDir();
        var path = dir.File("settings.yml", """
            # comments should not become values
            code: "001"
            count: 42
            enabled: true
            owners: [Café, Garden]
            layout: {width: 4, height: 5}
            """);
        var existing = dir.File("settings.toml", "# leave alone");
        var settings = Make.Settings();
        var listing = Automation.ListActions([path], settings);
        var evidence = Assert.Single(listing["conversion_discovery"]!["inputs"]!.AsArray())!;
        var routes = evidence["routes"]!.AsArray();
        Assert.Equal(["text.yaml.json", Route], routes.Select(r => (string?)r!["action"]));
        var pivot = routes[1]!;
        Assert.Equal(2, (int?)pivot["hops"]);
        Assert.Equal("normalized_structure", (string?)pivot["fidelity"]);
        Assert.Equal(["text.yaml.json", "text.json.toml"], pivot["steps"]!.AsArray().Select(n => (string?)n));
        Assert.True((bool?)pivot["review_fidelity"]);

        var expected = Path.Combine(dir.Path, "settings_2.toml");
        var plan = Automation.Plan(new(Route, [path], Make.NoParams, null), settings, CancellationToken.None);
        Assert.Equal(expected, (string?)Assert.Single(plan["groups"]!.AsArray())!["example_output"]);
        Assert.Equal(2, Directory.GetFileSystemEntries(dir.Path).Length);

        var before = File.ReadAllBytes(path);
        var stdout = new StringWriter();
        Assert.Equal(0, await Cli.RunAsync(["run", Route, "--json", path], stdout, new StringWriter(),
            () => (settings, null)));
        var result = JsonNode.Parse(stdout.ToString())!;
        Assert.Equal(expected, (string?)Assert.Single(result["outputs"]!.AsArray()));
        Assert.Equal(("""
            "code" = "001"
            "count" = 42
            "enabled" = true
            "owners" = ["Café", "Garden"]
            "layout" = {"width" = 4, "height" = 5}
            """ + "\n").Replace("\r\n", "\n"), File.ReadAllText(expected).Replace("\r\n", "\n"));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal("# leave alone", File.ReadAllText(existing));
        Assert.Equal(3, Directory.GetFileSystemEntries(dir.Path).Length);
        Assert.Empty(Directory.GetFiles(dir.Path, "*.json"));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.partial*"));
    }

    [Theory]
    [InlineData("missing: null")]
    [InlineData("id: 9223372036854775808")]
    [InlineData("- one\n- two")]
    [InlineData("value: &named test\nalias: *named")]
    [InlineData("{}")]
    public async Task Rejects_unrepresentable_values_without_writing_any_part(string source)
    {
        using var dir = new TestDir();
        var path = dir.File("bad.yaml", source);
        var settings = Make.Settings();
        var listing = Automation.ListActions([path], settings);
        var evidence = Assert.Single(listing["conversion_discovery"]!["inputs"]!.AsArray())!;
        Assert.DoesNotContain(evidence["routes"]!.AsArray(), route => (string?)route!["action"] == Route);
        Assert.Contains(evidence["unavailable_routes"]!.AsArray(), route => (string?)route!["action"] == Route);
        var run = await Automation.RunAsync(new(Route, [path], Make.NoParams, null),
            settings, null, CancellationToken.None);
        Assert.False((bool?)run["ok"]);
        Assert.Empty(run["outputs"]!.AsArray());
        Assert.Equal(source, File.ReadAllText(path));
        Assert.Single(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public async Task Refuses_oversized_or_canceled_inputs_without_setting_up_output()
    {
        using var dir = new TestDir();
        var path = dir.File("large.yaml", "word: " + new string('a', NativeConversionPivots.MaxInputBytes));
        var target = Path.Combine(dir.Path, "must-not-exist");
        var settings = Make.Settings();
        var evidence = Automation.ListActions([path], settings)["conversion_discovery"]!["inputs"]![0]!;
        Assert.Equal("unverified", (string?)evidence["evidence"]);
        Assert.Empty(evidence["routes"]!.AsArray());
        var ex = await Assert.ThrowsAsync<AutomationException>(() =>
            Automation.RunAsync(new(Route, [path], Make.NoParams, target), settings, null, CancellationToken.None));
        Assert.Equal("not_applicable", ex.Code);
        Assert.Throws<OperationCanceledException>(() => NativeConversionPivots.YamlToToml("a: 1", new(true)));
        Assert.False(Directory.Exists(target));
        Assert.Single(Directory.GetFileSystemEntries(dir.Path));
    }
}
