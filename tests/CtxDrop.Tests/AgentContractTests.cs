using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CtxDrop.Core;

namespace CtxDrop.Tests;

/// <summary>
/// The names AI agents and scripts depend on — action ids and their parameters, MCP tools and their inputs,
/// CLI commands, exit codes, error codes and settings keys — compared with a saved copy,
/// <c>tests/CtxDrop.Tests/Contract/agent-contract.json</c>. A rename or removal fails this test, so it has to be
/// deliberate: regenerate the copy and note the change in the changelog. Titles, descriptions and other
/// display text are left out, since changing them breaks nothing.
///
/// To regenerate after a deliberate change:
///   $env:CTXDROP_UPDATE_CONTRACT = '1'; dotnet test --filter AgentContract; Remove-Item Env:CTXDROP_UPDATE_CONTRACT
/// </summary>
public partial class AgentContractTests
{
    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CtxDrop.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("CtxDrop.slnx not found above the test output.");
    }

    static string SnapshotPath => Path.Combine(RepoRoot(), "tests", "CtxDrop.Tests", "Contract", "agent-contract.json");

    static JsonArray Sorted(IEnumerable<string> items) =>
        new([.. items.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(s => (JsonNode?)s)]);

    static JsonObject Actions()
    {
        var list = Automation.ListActions([], new Settings())["actions"]!.AsArray();
        var o = new JsonObject();
        foreach (var a in list.Select(n => n!.AsObject()).OrderBy(n => (string)n["id"]!, StringComparer.Ordinal))
        {
            var ps = new JsonObject();
            foreach (var p in a["params"]!.AsArray().Select(n => n!.AsObject()))
            {
                var po = new JsonObject { ["type"] = p["type"]!.DeepClone(), ["default"] = p["default"]?.DeepClone() };
                if (p["choices"] is JsonArray ch) po["choices"] = ch.DeepClone();
                ps[(string)p["key"]!] = po;
            }
            o[(string)a["id"]!] = new JsonObject { ["batch"] = a["batch"]!.DeepClone(), ["params"] = ps };
        }
        return o;
    }

    static async Task<JsonObject> McpTools()
    {
        var tools = (await McpServer.HandleAsync("tools/list", [], new Settings(), CancellationToken.None))["tools"]!.AsArray();
        var o = new JsonObject();
        foreach (var t in tools.Select(n => n!.AsObject()).OrderBy(n => (string)n["name"]!, StringComparer.Ordinal))
        {
            var schema = t["inputSchema"]!.AsObject();
            var props = new JsonObject();
            foreach (var (name, p) in schema["properties"]!.AsObject().OrderBy(kv => kv.Key, StringComparer.Ordinal))
                props[name] = p!["type"]?.DeepClone();
            var ann = t["annotations"]!.AsObject();
            o[(string)t["name"]!] = new JsonObject
            {
                ["inputs"] = props,
                ["required"] = Sorted(schema["required"]!.AsArray().Select(n => (string)n!)),
                ["readOnly"] = ann["readOnlyHint"]!.DeepClone(),
                ["destructive"] = ann["destructiveHint"]!.DeepClone(),
            };
        }
        return o;
    }

    static JsonObject ExitCodes()
    {
        var o = new JsonObject();
        foreach (var f in typeof(Automation).GetFields(BindingFlags.Public | BindingFlags.Static)
                     .Where(f => f.IsLiteral && f.Name.StartsWith("Exit", StringComparison.Ordinal))
                     .OrderBy(f => (int)f.GetRawConstantValue()!))
            o[f.Name] = (int)f.GetRawConstantValue()!;
        return o;
    }

    [GeneratedRegex(@"AutomationException\(\s*""([a-z_]+)""")] private static partial Regex ErrorCode();
    [GeneratedRegex(@"case\s+(""[^""]+""(?:\s+or\s+""[^""]+"")*)\s*:")] private static partial Regex CliCase();
    [GeneratedRegex(@"""([^""]+)""")] private static partial Regex Quoted();

    static JsonArray ErrorCodes() => Sorted(
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => ErrorCode().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)));

    static JsonArray CliWords() => Sorted(
        CliCase().Matches(File.ReadAllText(Path.Combine(RepoRoot(), "src", "CtxDrop", "Core", "Cli.cs")))
            .SelectMany(m => Quoted().Matches(m.Groups[1].Value).Select(q => q.Groups[1].Value)));

    static JsonArray SettingsKeys()
    {
        var keys = new List<string>();
        void Walk(JsonNode? n, string prefix)
        {
            if (n is not JsonObject o) return;
            foreach (var (k, v) in o)
            {
                keys.Add(prefix + k);
                Walk(v, prefix + k + ".");
            }
        }
        Walk(JsonNode.Parse(JsonSerializer.Serialize(new Settings(), SettingsStore.Options)), "");
        return Sorted(keys);
    }

    static async Task<string> Current()
    {
        var o = new JsonObject
        {
            ["note"] = "Names AI agents and scripts depend on. Regenerate only for a deliberate change (see AgentContractTests).",
            ["exit_codes"] = ExitCodes(),
            ["error_codes"] = ErrorCodes(),
            ["cli"] = CliWords(),
            ["mcp_tools"] = await McpTools(),
            ["actions"] = Actions(),
            ["settings_keys"] = SettingsKeys(),
        };
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }).ReplaceLineEndings("\n") + "\n";
    }

    [Fact]
    public async Task The_agent_contract_matches_the_saved_copy()
    {
        var now = await Current();
        if (Environment.GetEnvironmentVariable("CTXDROP_UPDATE_CONTRACT") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SnapshotPath)!);
            File.WriteAllText(SnapshotPath, now);
            return;
        }
        Assert.True(File.Exists(SnapshotPath), $"No saved contract at {SnapshotPath}. Generate it with CTXDROP_UPDATE_CONTRACT=1.");
        var saved = File.ReadAllText(SnapshotPath).ReplaceLineEndings("\n");
        if (saved == now) return;

        var a = saved.Split('\n'); var b = now.Split('\n');
        var diff = string.Join("\n", b.Except(a).Select(l => "+ " + l.Trim()).Concat(a.Except(b).Select(l => "- " + l.Trim())).Take(40));
        Assert.Fail("The agent contract changed (names AI agents and scripts rely on). If this is deliberate, regenerate "
            + "Contract/agent-contract.json with CTXDROP_UPDATE_CONTRACT=1 and add a changelog line.\n" + diff);
    }

    [Fact]
    public async Task The_contract_has_every_part()
    {
        var o = JsonNode.Parse(await Current())!.AsObject();
        Assert.Equal(0, (int)o["exit_codes"]!["ExitOk"]!);
        Assert.Contains("unknown_action", o["error_codes"]!.AsArray().Select(n => (string)n!));
        Assert.Contains("run", o["cli"]!.AsArray().Select(n => (string)n!));
        Assert.NotNull(o["mcp_tools"]!["ctxdrop_run_action"]);
        Assert.NotNull(o["actions"]!["video.gif"]);
        Assert.NotEmpty(o["settings_keys"]!.AsArray());
        Assert.DoesNotContain(o["actions"]!.AsObject(), kv => kv.Key.StartsWith("custom.", StringComparison.Ordinal));
    }
}
