using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Text.Json.Nodes;
using CtxDrop.Core;
using Xunit;

namespace CtxDrop.Tests;

public class AutomationTests
{
    static string MakePng(TestDir dir, string name = "pic.png", int w = 64, int h = 48)
    {
        var path = System.IO.Path.Combine(dir.Path, name);
        using var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Color.CornflowerBlue);
        bmp.Save(path, ImageFormat.Png);
        return path;
    }

    [Theory]
    [InlineData(new[] { "run", "video.gif" }, true)]
    [InlineData(new[] { "--help" }, true)]
    [InlineData(new[] { "MCP" }, true)]
    [InlineData(new[] { @"C:\clips\run" }, false)]
    [InlineData(new[] { "run.mp4" }, false)]
    [InlineData(new[] { @"C:\a.png", "run" }, false)]
    [InlineData(new string[0], false)]
    public void Commands_are_told_apart_from_dropped_paths(string[] args, bool isCommand) =>
        Assert.Equal(isCommand, Cli.IsCommand(args));

    [Fact]
    public void Read_only_settings_load_does_not_initialize_a_config_file()
    {
        using var dir = new TestDir();
        var config = Path.Combine(dir.Path, "fresh-install", "config.json");
        var (settings, warning) = SettingsStore.LoadReadOnly(config);
        Assert.Null(warning);
        Assert.Equal("glass", settings.Theme);
        Assert.Empty(Directory.GetFileSystemEntries(dir.Path));
    }

    [Fact]
    public async Task Plan_uses_real_selection_and_keep_both_names_without_touching_disk()
    {
        using var dir = new TestDir();
        var input = dir.File("example.txt", "read only"u8.ToArray());
        var existing = dir.File("example.md", "keep me"u8.ToArray());
        var s = new Settings();
        var plan = Automation.Plan(new("text.txt.md", [input, existing], new Dictionary<string, string>(), null),
            s, CancellationToken.None);
        Assert.True(plan["dry_run"]!.GetValue<bool>());
        Assert.Equal("keep_both", (string?)plan["collision_policy"]);
        var group = Assert.Single(plan["groups"]!.AsArray())!;
        var estimate = Path.Combine(dir.Path, "example_2.md");
        Assert.Equal(estimate, (string?)group["example_output"]);
        Assert.Equal(existing, (string?)group["likely_collision"]);
        Assert.Equal(existing, (string?)Assert.Single(plan["not_applicable"]!.AsArray()));
        Assert.Equal(2, Directory.GetFileSystemEntries(dir.Path).Length);
        var executed = await Automation.RunAsync(new("text.txt.md", [input], new Dictionary<string, string>(), null),
            s, null, CancellationToken.None);
        Assert.Equal(estimate, (string?)Assert.Single(executed["outputs"]!.AsArray()));
        Assert.Equal("keep me", File.ReadAllText(existing));
        Assert.Equal("read only", File.ReadAllText(input));
    }

    [Fact]
    public async Task Cli_plan_does_not_create_output_folder_and_run_override_does_not_leak()
    {
        using var dir = new TestDir();
        var input = dir.File("example.txt", "read only"u8.ToArray());
        var outDir = Path.Combine(dir.Path, "new-output");
        var settings = new Settings();
        var stdout = new StringWriter();
        var code = await Cli.RunAsync(["plan", "text.txt.html", "--out-dir", outDir, "--json", input], stdout,
            new StringWriter(), () => (settings, null));
        Assert.Equal(0, code);
        var plan = JsonNode.Parse(stdout.ToString())!;
        Assert.Equal("ctxdrop.plan/1", (string?)plan["schema"]);
        Assert.Equal(outDir, (string?)plan["output_override"]);
        Assert.Equal(Path.Combine(outDir, "example.html"), (string?)plan["groups"]![0]!["example_output"]);
        Assert.False(Directory.Exists(outDir));

        var run = await Automation.RunAsync(new("text.txt.html", [input], new Dictionary<string, string>(), outDir),
            settings, null, CancellationToken.None);
        Assert.True(run["ok"]!.GetValue<bool>());
        Assert.True(File.Exists(Path.Combine(outDir, "example.html")));
        Assert.Equal("beside", settings.OutputLocation);
        Assert.Null(settings.OutputFolder);
        var next = Automation.Plan(new("text.txt.html", [input], new Dictionary<string, string>(), null), settings, CancellationToken.None);
        Assert.Equal(Path.Combine(dir.Path, "example.html"), (string?)next["groups"]![0]!["example_output"]);
    }

    [Fact]
    public void Plan_and_action_discovery_report_folder_scan_truncation()
    {
        using var dir = new TestDir();
        dir.File("one.txt", "one"u8.ToArray());
        dir.File("two.txt", "two"u8.ToArray());
        var settings = new Settings { MaxFolderFiles = 1 };
        foreach (var result in new[] { Automation.ListActions([dir.Path], settings),
            Automation.Plan(new("text.txt.html", [dir.Path], new Dictionary<string, string>(), null), settings, CancellationToken.None) })
        {
            Assert.True(result["truncated"]!.GetValue<bool>());
            Assert.Equal(1, result["discovered_count"]!.GetValue<int>());
        }
        Assert.Equal(2, Directory.GetFileSystemEntries(dir.Path).Length);
    }

    [Fact]
    public void Plan_warns_when_an_action_can_modify_the_source_without_doing_it()
    {
        using var dir = new TestDir();
        var input = dir.File("source.txt", "untouched"u8.ToArray());
        var plan = Automation.Plan(new("file.rename", [input],
            new Dictionary<string, string> { ["find"] = "source", ["replace"] = "renamed" }, null),
            new Settings(), CancellationToken.None);
        Assert.True(plan["may_change_inputs"]!.GetValue<bool>());
        Assert.Null(plan["groups"]![0]!["example_output"]);
        Assert.Equal("untouched", File.ReadAllText(input));
        Assert.False(File.Exists(Path.Combine(dir.Path, "renamed.txt")));
    }

    [Fact]
    public void Multi_file_batch_plan_does_not_guess_output_names()
    {
        using var dir = new TestDir();
        var a = dir.File("a.txt", "one"u8.ToArray());
        var b = dir.File("b.txt", "two"u8.ToArray());
        var plan = Automation.Plan(new("file.zip", [a, b], new Dictionary<string, string>(), null),
            new Settings(), CancellationToken.None);
        var group = Assert.Single(plan["groups"]!.AsArray())!;
        Assert.Equal(2, group["inputs"]!.AsArray().Count);
        Assert.Null(group["example_output"]);
        Assert.Equal(2, Directory.GetFileSystemEntries(dir.Path).Length);
    }

    [Fact]
    public void Gui_ffmpeg_install_is_recognized()
    {
        Assert.True(Cli.IsGuiFfmpegInstall(["ffmpeg", "install", "--gui", "--language", "de"]));
        Assert.False(Cli.IsGuiFfmpegInstall(["ffmpeg", "install"]));
    }

    [Fact]
    public async Task Run_resizes_into_out_dir_and_reports_outputs()
    {
        using var dir = new TestDir();
        var png = MakePng(dir);
        var outDir = System.IO.Path.Combine(dir.Path, "out");
        var r = await Automation.RunAsync(new("image.resize", [png],
            new Dictionary<string, string> { ["percent"] = "50" }, outDir), new Settings(), null, CancellationToken.None);

        Assert.True(r["ok"]!.GetValue<bool>());
        var output = r["outputs"]![0]!.GetValue<string>();
        Assert.StartsWith(outDir, output);
        using var img = Image.FromFile(output);
        Assert.Equal(32, img.Width);
    }

    [Fact]
    public async Task Run_never_overwrites()
    {
        using var dir = new TestDir();
        var png = MakePng(dir);
        var s = new Settings();
        var a = await Automation.RunAsync(new("image.jpg", [png], new Dictionary<string, string>(), null), s, null, CancellationToken.None);
        var b = await Automation.RunAsync(new("image.jpg", [png], new Dictionary<string, string>(), null), s, null, CancellationToken.None);
        Assert.NotEqual(a["outputs"]![0]!.GetValue<string>(), b["outputs"]![0]!.GetValue<string>());
        Assert.EndsWith("pic_2.jpg", b["outputs"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task Batch_hash_returns_text()
    {
        using var dir = new TestDir();
        var f = dir.File("a.txt", Encoding.ASCII.GetBytes("hello"));
        var r = await Automation.RunAsync(new("file.hash", [f], new Dictionary<string, string>(), null), new Settings(), null, CancellationToken.None);
        Assert.Contains("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", r["results"]![0]!["text"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("nope", "unknown_action")]
    [InlineData("file.copypath", "ui_only_action")]
    [InlineData("video.gif", "not_applicable")]
    public async Task Run_rejects_with_stable_codes(string action, string code)
    {
        using var dir = new TestDir();
        var png = MakePng(dir);
        var ex = await Assert.ThrowsAsync<AutomationException>(() =>
            Automation.RunAsync(new(action, [png], new Dictionary<string, string>(), null), new Settings(), null, CancellationToken.None));
        Assert.Equal(code, ex.Code);
    }

    [Theory]
    [InlineData("fps", "999", "bad_param")]
    [InlineData("fps", "abc", "bad_param")]
    [InlineData("start", "1:xx", "bad_param")]
    [InlineData("colour", "red", "unknown_param")]
    public void Params_are_validated(string key, string value, string code)
    {
        var gif = ActionRegistry.Create(new Settings()).Single(a => a.Id == "video.gif.custom");
        var ex = Assert.Throws<AutomationException>(() => Automation.ResolveParams(gif, new Dictionary<string, string> { [key] = value }));
        Assert.Equal(code, ex.Code);
    }

    [Fact]
    public void Params_merge_with_defaults()
    {
        var gif = ActionRegistry.Create(new Settings()).Single(a => a.Id == "video.gif.custom");
        var v = Automation.ResolveParams(gif, new Dictionary<string, string> { ["FPS"] = "12", ["start"] = "0:05" });
        Assert.Equal("12", v["fps"]);
        Assert.Equal("480", v["width"]);
        Assert.Equal("0:05", v["start"]);
    }

    [Fact]
    public void Action_list_filters_by_file_and_hides_ui_only_actions()
    {
        using var dir = new TestDir();
        var png = MakePng(dir);
        var all = Automation.ListActions([], new Settings())["actions"]!.AsArray().Select(a => (string)a!["id"]!).ToList();
        Assert.Contains("video.gif", all);
        Assert.DoesNotContain("file.reveal", all);

        var forPng = Automation.ListActions([png], new Settings())["actions"]!.AsArray();
        var ids = forPng.Select(a => (string)a!["id"]!).ToList();
        Assert.Contains("image.jpg", ids);
        Assert.DoesNotContain("image.png", ids);
        Assert.DoesNotContain("video.gif", ids);
        Assert.Equal("no", (string)forPng.First(a => (string)a!["id"]! == "image.jpg")!["needs_ffmpeg"]!);
    }

    [Fact]
    public async Task Cli_prints_one_json_object_and_exit_code()
    {
        using var dir = new TestDir();
        var png = MakePng(dir);
        var o = new StringWriter();
        var e = new StringWriter();
        int code = await Cli.RunAsync(["detect", "--json", png], o, e);
        Assert.Equal(0, code);
        var json = JsonNode.Parse(o.ToString())!;
        Assert.Equal("image", (string)json["items"]![0]!["kind"]!);

        o = new StringWriter();
        code = await Cli.RunAsync(["run", "video.gif", "--json", png], o, e);
        Assert.Equal(1, code);
        Assert.Equal("not_applicable", (string)JsonNode.Parse(o.ToString())!["error"]!["code"]!);

        code = await Cli.RunAsync(["run", "--bogus"], new StringWriter(), new StringWriter());
        Assert.Equal(2, code);
    }

    [Fact]
    public async Task Cli_option_without_a_value_names_what_it_needs()
    {
        // A trailing --set used to be reported as an "unknown option"; the message
        // now names the option and what it needs instead.
        var e = new StringWriter();
        int code = await Cli.RunAsync(["run", "file.hash", "--set"], new StringWriter(), e);
        Assert.Equal(2, code);
        Assert.Contains("--set must have a value", e.ToString());

        e = new StringWriter();
        code = await Cli.RunAsync(["run", "file.hash", "--out-dir"], new StringWriter(), e);
        Assert.Equal(2, code);
        Assert.Contains("--out-dir must have a folder path", e.ToString());
    }

    [Fact]
    public async Task Mcp_initialize_negotiates_and_lists_tools()
    {
        var init = await McpServer.HandleAsync("initialize", new JsonObject { ["protocolVersion"] = "2025-06-18" }, new Settings(), CancellationToken.None);
        Assert.Equal("2025-06-18", (string)init["protocolVersion"]!);
        var unknown = await McpServer.HandleAsync("initialize", new JsonObject { ["protocolVersion"] = "1999-01-01" }, new Settings(), CancellationToken.None);
        Assert.Equal(McpServer.SupportedProtocolVersions[0], (string)unknown["protocolVersion"]!);

        var tools = (await McpServer.HandleAsync("tools/list", [], new Settings(), CancellationToken.None))["tools"]!.AsArray();
        Assert.Equal(["ctxdrop_list_actions", "ctxdrop_detect_files", "ctxdrop_plan_action", "ctxdrop_run_action", "ctxdrop_extract_context", "ctxdrop_bundle_context", "ctxdrop_search_context", "ctxdrop_context_schema", "ctxdrop_ffmpeg_status", "ctxdrop_libreoffice_status", "ctxdrop_list_backups", "ctxdrop_undo_backup", "ctxdrop_delete_backup", "ctxdrop_install_ffmpeg", "ctxdrop_list_chains", "ctxdrop_run_chain"],
            tools.Select(t => (string)t!["name"]!));
    }

    [Fact]
    public async Task Mcp_tool_call_runs_and_reports_errors_as_tool_errors()
    {
        using var dir = new TestDir();
        var png = MakePng(dir);
        var ok = await McpServer.HandleAsync("tools/call", new JsonObject
        {
            ["name"] = "ctxdrop_run_action",
            ["arguments"] = new JsonObject { ["action"] = "image.thumb", ["paths"] = new JsonArray(png) },
        }, new Settings(), CancellationToken.None);
        Assert.False(ok["isError"]!.GetValue<bool>());
        Assert.True(File.Exists((string)ok["structuredContent"]!["outputs"]![0]!));

        var bad = await McpServer.HandleAsync("tools/call", new JsonObject
        {
            ["name"] = "ctxdrop_run_action",
            ["arguments"] = new JsonObject { ["action"] = "image.thumb", ["paths"] = new JsonArray("relative.png") },
        }, new Settings(), CancellationToken.None);
        Assert.True(bad["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Mcp_stdio_loop_answers_requests_sent_before_stdin_closes()
    {
        var input = new MemoryStream(Encoding.UTF8.GetBytes(
            "{\"jsonrpc\":\"2.0\",\"id\":\"init\",\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-11-25\",\"capabilities\":{},\"clientInfo\":{\"name\":\"fixture\",\"version\":\"1\"}}}\n" +
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}\n" +
            "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n" +
            "not json\n" +
            "{\"jsonrpc\":\"2.0\",\"id\":\"b\",\"method\":\"nope\"}\n"));
        var output = new MemoryStream();
        await McpServer.RunAsync(input, output, new Settings(), CancellationToken.None);
        var lines = Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => JsonNode.Parse(l)!).ToList();
        Assert.Equal(4, lines.Count);
        Assert.Contains(lines, l => l["id"]?.ToJsonString() == "1" && l["result"] != null);
        Assert.Contains(lines, l => l["error"]?["code"]?.GetValue<int>() == -32700);
        Assert.Contains(lines, l => l["id"]?.ToJsonString() == "\"b\"" && l["error"]?["code"]?.GetValue<int>() == -32601);
    }

    [Fact]
    public void Ai_setup_snippets_are_valid()
    {
        var exe = @"C:\Users\A B\AppData\Local\Programs\CtxDrop\CtxDrop.exe";
        Assert.Equal(exe, (string)JsonNode.Parse(AiSetup.McpJson(exe))!["mcpServers"]!["ctxdrop"]!["command"]!);
        Assert.Contains($"command = '{exe}'", AiSetup.CodexToml(exe));
        Assert.Equal($"claude mcp add ctxdrop -- \"{exe}\" mcp", AiSetup.ClaudeCode(exe));
    }
}
