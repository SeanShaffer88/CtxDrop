using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CtxDrop.Core;

namespace CtxDrop.Tests;

public sealed class McpRestrictedTests
{
    static JsonObject Extract(string path) => new() { ["paths"] = new JsonArray(path) };
    static void Refused(string code, Action action)
    {
        var error = Assert.Throws<AutomationException>(action);
        Assert.Equal(code, error.Code);
        Assert.DoesNotContain("private", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Empty_roots_allow_pure_schema_and_deny_files_and_every_other_tool()
    {
        using var policy = new McpAccessPolicy([]);
        Assert.True(Cli.LoadCommandSettings(["mcp", "--restricted"]).Settings.LoadFailed);
        Assert.True(Cli.LoadCommandSettings(["mcp", "--allow-root", @"C:\private"]).Settings.LoadFailed);
        Assert.NotNull(policy.Call("ctxdrop_context_schema", new() { ["name"] = "Contacts" }, default)["properties"]);
        Refused("permission_denied", () => policy.Call("ctxdrop_extract_context", Extract(@"C:\private\file.txt"), default));
        foreach (string tool in new[] { "ctxdrop_list_actions", "ctxdrop_detect_files", "ctxdrop_plan_action", "ctxdrop_run_action", "ctxdrop_bundle_context", "ctxdrop_list_chains", "ctxdrop_run_chain", "ctxdrop_ffmpeg_status", "ctxdrop_install_ffmpeg", "ctxdrop_list_backups", "ctxdrop_delete_backup", "ctxdrop_undo_backup", "unknown" })
            Refused("operation_not_allowed", () => policy.Call(tool, new() { ["paths"] = new JsonArray(@"C:\private\missing.txt") }, default));
    }

    [Theory]
    [InlineData("--restricted")]
    [InlineData("--allow-root")]
    public async Task Restricted_flags_on_other_commands_fail_before_settings_load(string flag)
    {
        using var stdout = new StringWriter(); using var stderr = new StringWriter();
        string[] args = flag == "--allow-root" ? ["version", flag, @"C:\private"] : ["version", flag];
        int code = await Cli.RunAsync(args, stdout, stderr, () => throw new InvalidOperationException("Settings must not load."));
        Assert.Equal(Automation.ExitUsage, code);
    }

    [Fact]
    public async Task Roots_without_restricted_and_missing_root_value_fail_before_settings()
    {
        foreach (string[] args in new[] { new[] { "mcp", "--allow-root", @"C:\private" }, new[] { "mcp", "--restricted", "--allow-root" } })
        {
            using var stdout = new StringWriter(); using var stderr = new StringWriter();
            Assert.Equal(Automation.ExitUsage, await Cli.RunAsync(args, stdout, stderr, () => throw new InvalidOperationException("Settings must not load.")));
        }
    }

    [Theory]
    [InlineData(".md")]
    [InlineData(".cs")]
    [InlineData(".txt")]
    public async Task Authorized_text_matches_canonical_extraction_and_hashes_the_same_bytes(string extension)
    {
        using var dir = new TestDir();
        string file = dir.File("example" + extension, "# Title\n\nprivate local text.\n");
        string[] roots = [dir.Path];
        using var policy = new McpAccessPolicy(roots);
        roots[0] = @"C:\private"; // Mutating caller input cannot change startup permission.
        var result = policy.Call("ctxdrop_extract_context", Extract(file), default);
        var actual = Assert.Single(result["objects"]!.AsArray())!;
        var expected = ContextObjects.ToJson(await ContextObjects.ExtractAsync(Make.Item(file, dir.Path), Make.Settings(), default));
        Assert.True(JsonNode.DeepEquals(expected, actual));
        Assert.Equal("sha256:" + Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file))), (string?)actual["file"]?["id"]);
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void Existing_bundle_search_and_projection_never_follow_embedded_paths()
    {
        using var dir = new TestDir();
        var context = ContextObjects.ToJson(ContextObjects.ExtractTextSnapshot("mail.txt", "a@example.test"u8.ToArray(), default));
        string file = dir.File("bundle.json", new JsonObject { ["schema"] = "ctxdrop.bundle/1", ["files"] = new JsonArray(new JsonObject { ["path"] = @"C:\private\not-read.txt", ["context"] = context }) }.ToJsonString());
        using var policy = new McpAccessPolicy([dir.Path]);
        var result = policy.Call("ctxdrop_search_context", new() { ["bundle_path"] = file, ["query"] = "example" }, default);
        Assert.Single(result["matches"]!.AsArray());
        Assert.NotNull(policy.Call("ctxdrop_context_schema", new() { ["bundle_path"] = file, ["name"] = "Contacts" }, default));
        Assert.Single(Directory.GetFiles(dir.Path));
    }

    [Fact]
    public void Traversal_sibling_prefix_network_device_ADS_and_relative_paths_are_refused()
    {
        using var dir = new TestDir();
        using var policy = new McpAccessPolicy([dir.Path]);
        foreach (string path in new[] { "private.txt", dir.Path + @"\..\private.txt", dir.Path + @"-sibling\private.txt", @"\\server\share\private.txt", @"\\?\C:\private.txt", @"\\.\C:\private.txt", dir.Path + @"\private.txt:stream", dir.Path + @"\private.txt. " })
            Refused("permission_denied", () => policy.Call("ctxdrop_extract_context", Extract(path), default));
        Refused("unsupported", () => { using var root = new McpAccessPolicy([Path.GetPathRoot(dir.Path)!]); });
    }

    [Fact]
    public void Auxiliary_options_and_unqualified_formats_are_rejected_before_the_missing_path_is_opened()
    {
        using var dir = new TestDir(); using var policy = new McpAccessPolicy([dir.Path]);
        foreach (string key in new[] { "speech", "model", "video_frames", "recurse_archives", "pdf_form_values", "output_dir" })
        {
            var args = Extract(Path.Combine(dir.Path, "private.txt")); args["params"] = new JsonObject { [key] = true };
            Refused("operation_not_allowed", () => policy.Call("ctxdrop_extract_context", args, default));
        }
        foreach (string extension in new[] { ".pdf", ".zip", ".mp4", ".png", ".html" })
            Refused("operation_not_allowed", () => policy.Call("ctxdrop_extract_context", Extract(Path.Combine(dir.Path, "private" + extension)), default));
    }

    [Fact]
    public void Input_limit_cancellation_and_disposal_stop_reads()
    {
        using var dir = new TestDir(); string file = dir.File("large.txt", new byte[McpAccessPolicy.MaxInputBytes + 1]);
        using var policy = new McpAccessPolicy([dir.Path]);
        Refused("input_too_large", () => policy.Call("ctxdrop_extract_context", Extract(file), default));
        using var stop = new CancellationTokenSource(); stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => policy.Call("ctxdrop_extract_context", Extract(file), stop.Token));
        policy.Dispose();
        Assert.Throws<ObjectDisposedException>(() => policy.Call("ctxdrop_extract_context", Extract(file), default));
    }

    [Fact]
    public void Ordinary_file_links_and_linked_ancestors_are_denied()
    {
        using var dir = new TestDir(); string original = dir.File("original.txt", "private fixture");
        string hard = Path.Combine(dir.Path, "hard.txt");
        Assert.True(CreateHardLink(hard, original, 0));
        using (var policy = new McpAccessPolicy([dir.Path]))
            Refused("permission_denied", () => policy.Call("ctxdrop_extract_context", Extract(hard), default));
        File.Delete(hard);
        string target = Path.Combine(dir.Path, "target"); Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "file.txt"), "private fixture");
        string junction = Path.Combine(dir.Path, "linked");
        // Owned junction fixture; cmd never receives untrusted path input.
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("/c"); start.ArgumentList.Add("mklink"); start.ArgumentList.Add("/J"); start.ArgumentList.Add(junction); start.ArgumentList.Add(target);
        using var process = System.Diagnostics.Process.Start(start)!; process.WaitForExit(); Assert.Equal(0, process.ExitCode);
        try
        {
            using var policy = new McpAccessPolicy([dir.Path]);
            Refused("permission_denied", () => policy.Call("ctxdrop_extract_context", Extract(Path.Combine(junction, "file.txt")), default));
            Refused("permission_denied", () => { using var root = new McpAccessPolicy([junction]); });
        }
        finally { Directory.Delete(junction); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Wire_discovery_and_denial_work_for_legacy_and_modern_requests(bool modern)
    {
        using var policy = new McpAccessPolicy([]);
        JsonObject Metadata() => modern ? new() { ["_meta"] = new JsonObject { ["io.modelcontextprotocol/protocolVersion"] = "2026-07-28", ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject() } } : [];
        var call = Metadata(); call["name"] = "ctxdrop_run_action"; call["arguments"] = new JsonObject { ["paths"] = new JsonArray(@"C:\private\not-read.txt") };
        var messages = new List<JsonObject>();
        if (!modern) messages.Add(new() { ["id"] = 0, ["method"] = "initialize", ["params"] = new JsonObject { ["protocolVersion"] = "2025-11-25" } });
        messages.Add(new() { ["id"] = 1, ["method"] = "tools/list", ["params"] = Metadata() });
        messages.Add(new() { ["id"] = 2, ["method"] = "tools/call", ["params"] = call });
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(string.Join('\n', messages.Select(value => value.ToJsonString())) + "\n")); using var output = new MemoryStream();
        await McpServer.RunRestrictedAsync(input, output, policy, default);
        var responses = Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!).ToArray();
        var tools = responses.Single(response => (int?)response["id"] == 1)["result"]!["tools"]!.AsArray();
        Assert.Equal(3, tools.Count);
        Assert.All(tools, tool => Assert.Contains("Restricted MCP mode", (string?)tool?["description"]));
        var denied = responses.Single(response => (int?)response["id"] == 2)["result"]!;
        Assert.True((bool?)denied["isError"]); Assert.Contains("operation_not_allowed", denied.ToJsonString()); Assert.DoesNotContain("private", denied.ToJsonString());
    }

    [Fact]
    public async Task Wire_cancellation_is_received_while_a_restricted_read_runs()
    {
        using var dir = new TestDir();
        string file = dir.File("large.txt", Encoding.UTF8.GetBytes(new string('x', McpAccessPolicy.MaxInputBytes)));
        using var policy = new McpAccessPolicy([dir.Path]);
        var messages = new JsonArray(
            new JsonObject { ["id"] = 0, ["method"] = "initialize", ["params"] = new JsonObject { ["protocolVersion"] = "2025-11-25" } },
            new JsonObject { ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "ctxdrop_extract_context", ["arguments"] = Extract(file) } },
            new JsonObject { ["method"] = "notifications/cancelled", ["params"] = new JsonObject { ["requestId"] = 1 } },
            new JsonObject { ["id"] = 2, ["method"] = "ping", ["params"] = new JsonObject() });
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(messages.ToJsonString() + "\n")); using var output = new MemoryStream();
        await McpServer.RunRestrictedAsync(input, output, policy, default).WaitAsync(TimeSpan.FromSeconds(5));
        var replies = Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!).ToArray();
        Assert.DoesNotContain(replies, reply => (int?)reply["id"] == 1);
        Assert.Contains(replies, reply => (int?)reply["id"] == 2 && reply["result"] is JsonObject);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLink(string link, string target, nint security);
}
