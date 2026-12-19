using System.Text;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class CodeStructureTests
{
    const string Id = "text.code.structure";

    static bool Offered(string path) => Automation.ListActions([path], Make.Settings())["actions"]!.AsArray()
        .Any(a => (string?)a!["id"] == Id);

    [Fact]
    public void Menu_and_automation_require_source_extension_and_text_evidence()
    {
        using var d = new TestDir();
        string source = d.File("demo.PY", "from example import thing\ndef Demo():\n    pass\n");
        string binary = d.File("renamed.py", [137, 80, 78, 71, 13, 10, 26, 10]);
        string config = d.File("not-code.txt", "def Demo(): pass");
        Assert.True(Offered(source));
        Assert.False(Offered(binary));
        Assert.False(Offered(config));
        Assert.False(Offered(d.File("large.cs", new string('x', 256 * 1024 + 1))));
        var items = PathIngest.Ingest([source, binary, config], 3).Items;
        foreach (var i in items) Detector.Classify(i);
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == Id);
        Assert.Equal(source, Assert.Single(MenuContentEvidence.Targets(action, items, MenuContentEvidence.Inspect(items))).Path);
    }

    [Fact]
    public async Task Cli_and_mcp_reports_do_not_echo_import_paths_route_literals_or_source_bodies()
    {
        using var d = new TestDir();
        byte[] raw = Encoding.UTF8.GetBytes("import SECRET_MODULE;\nfunction Demo() { throw 'SECRET_BODY'; }\nrouter.get('/SECRET_ROUTE', Demo);\n");
        string source = d.File("demo.js", raw);
        string existing = d.File("demo_structure.json", "keep this");
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int result = await Cli.RunAsync(["run", Id, "--json", source], stdout, stderr, () => (Make.Settings(), null));
        Assert.True(result == 0, stderr.ToString());
        string output = (string?)Assert.Single(JsonNode.Parse(stdout.ToString())!["outputs"]!.AsArray()) ?? "";
        Assert.NotEqual(existing, output);
        Assert.Equal("keep this", File.ReadAllText(existing));
        Assert.Equal(raw, File.ReadAllBytes(source));
        Check(output);

        byte[] utf16 = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(Encoding.UTF8.GetString(raw))];
        string second = d.File("other.js", utf16);
        var response = await McpServer.HandleAsync("tools/call", new JsonObject
        {
            ["name"] = "ctxdrop_run_action",
            ["arguments"] = new JsonObject { ["action"] = Id, ["paths"] = new JsonArray(second) },
        }, Make.Settings(), default);
        Assert.False((bool?)response["isError"] ?? false, response.ToJsonString());
        Check(Path.Combine(d.Path, "other_structure.json"));
        Assert.Equal(utf16, File.ReadAllBytes(second));

        static void Check(string path)
        {
            var body = File.ReadAllText(path);
            Assert.DoesNotContain("SECRET", body);
            var json = JsonNode.Parse(body)!;
            Assert.True((bool)json["heuristic"]!);
            var hints = json["hints"]!.AsArray();
            Assert.Equal(new[] { "import", "outline", "route" }, hints.Select(h => (string?)h!["kind"]));
            Assert.Equal(new[] { 1, 2, 3 }, hints.Select(h => (int)h!["line"]!));
            Assert.Equal("Demo", (string?)hints[1]!["identifier"]);
        }
    }

    [Fact]
    public async Task Execution_rechecks_full_content_and_leaves_no_partial_output()
    {
        using var d = new TestDir();
        string source = d.File("deceptive.cs", new string(' ', 600) + "\0not source");
        var item = Make.Item(source, d.Path);
        Assert.True(Offered(source)); // bounded discovery checks the header only
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == Id);
        var result = await new JobRunner(1).RunAsync(action, [item], Make.NoParams, Make.Settings(),
            new Tools(null), new Recorder(), default);
        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Equal(source, Assert.Single(Directory.GetFileSystemEntries(d.Path)));
    }

    [Fact]
    public void Report_bounds_result_count_and_marks_truncation()
    {
        using var d = new TestDir();
        string source = d.File("many.py", string.Concat(Enumerable.Repeat("def Demo(): pass\n", 1200)));
        var report = CodeStructure.Read(source, ".py", default);
        Assert.Equal(1000, report.hints.Length);
        Assert.True(report.truncated);
    }
    [Fact]
    public void Malformed_encodings_and_cancellation_are_rejected()
    {
        using var d = new TestDir();
        foreach (byte[] bytes in new byte[][] { [0xC3, 0x28], [0xFF, 0xFE, 0x41], [0xFE, 0xFF, 0xD8, 0x00] })
            Assert.Throws<ToolException>(() => CodeStructure.Read(d.File(Guid.NewGuid() + ".cs", bytes), ".cs", default));
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => CodeStructure.Read(d.File("cancel.cs", "class A {}"), ".cs", stop.Token));
    }

    [Fact]
    public void Source_selection_is_bounded()
    {
        var action = ActionRegistry.Create(Make.Settings()).Single(a => a.Id == Id);
        using var d = new TestDir();
        var item = Make.Item(d.File("source.cs", "class A {}"), d.Path);
        Assert.Null(action.Selection!(Enumerable.Repeat(item, 32).ToArray()));
        Assert.NotNull(action.Selection!(Enumerable.Repeat(item, 33).ToArray()));
    }}
