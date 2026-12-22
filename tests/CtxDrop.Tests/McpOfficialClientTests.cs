using System.IO.Pipes;
using CtxDrop.Core;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace CtxDrop.Tests;

/// <summary>
/// CtxDrop's own MCP server against the official MCP C# SDK client (test-only dependency). The SDK client prefers
/// the newest protocol revision it knows (2026-07-28, which has no initialize handshake); these tests prove that it
/// speaks the modern per-request revision and retained initialization revisions. These tests prove real SDK
/// discovery/negotiation, listing and tool calls rather than a simulated client.
/// </summary>
public class McpOfficialClientTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task Negotiation_capture_forwards_fragmented_bytes_without_recording_payloads()
    {
        const string request = "{\"id\":1,\"method\":\"server/discover\",\"params\":{\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\",\"io.modelcontextprotocol/clientInfo\":{\"name\":\"private-é-value\"},\"unknown-secret\":\"private-value\"},\"arguments\":\"private-arguments\"}}\n";
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(request);
        using var capture = new McpNegotiationCapture();
        using var underlying = new MemoryStream(bytes);
        using (var stream = capture.Wrap(underlying, 0))
        {
            using var received = new MemoryStream();
            var fragment = new byte[1];
            while (true)
            {
                int count = await stream.ReadAsync(fragment.AsMemory());
                if (count == 0) break;
                received.Write(fragment, 0, count);
            }
            Assert.Equal(bytes, received.ToArray());
        }
        Assert.True(underlying.CanRead); // wrapper never owns the pipe
        string metadata = capture.Describe();
        Assert.Contains("server/discover", metadata);
        Assert.Contains("2026-07-28", metadata);
        Assert.Contains("Object", metadata);
        Assert.DoesNotContain("private", metadata);
        Assert.DoesNotContain("unknown-secret", metadata);
        Assert.DoesNotContain("arguments", metadata);
    }

    [Fact]
    public async Task Capture_limits_never_truncate_forwarded_streams()
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(new string('x', 32768));
        using var capture = new McpNegotiationCapture();
        using var underlying = new MemoryStream();
        using (var stream = capture.Wrap(underlying, 1))
        {
            await stream.WriteAsync(bytes.AsMemory());
            await stream.FlushAsync();
        }
        Assert.Equal(bytes, underlying.ToArray());
        Assert.Contains("\"bytes\":16384", capture.Describe());
        Assert.Contains("\"stopped\":true", capture.Describe());
        Assert.DoesNotContain("xxxx", capture.Describe());
        using var frameLimit = new McpNegotiationCapture();
        frameLimit.Observe(0, System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("{\"method\":\"notifications/initialized\"}\n", 20))));
        Assert.Contains("\"frames\":16", frameLimit.Describe());
        Assert.Contains("\"stopped\":true", frameLimit.Describe());
    }

    async Task WithClient(string? protocolVersion, Func<McpClient, Task> body, McpAccessPolicy? policy = null)
    {
        // Two one-way pipes: client → server and server → client.
        using var toServer = new AnonymousPipeServerStream(PipeDirection.Out);
        using var serverIn = new AnonymousPipeClientStream(PipeDirection.In, toServer.ClientSafePipeHandle);
        using var toClient = new AnonymousPipeServerStream(PipeDirection.Out);
        using var clientIn = new AnonymousPipeClientStream(PipeDirection.In, toClient.ClientSafePipeHandle);
        var stop = new CancellationTokenSource();
        using var capture = new McpNegotiationCapture();
        using var recordedInput = capture.Wrap(serverIn, 0);
        using var recordedOutput = capture.Wrap(toClient, 1);
        var server = Task.Run(() => policy is null ? McpServer.RunAsync(recordedInput, recordedOutput, new Settings(), stop.Token) : McpServer.RunRestrictedAsync(recordedInput, recordedOutput, policy, stop.Token));

        var transport = new StreamClientTransport(toServer, clientIn);
        McpClient? client = null;
        Exception? primary = null;
        try
        {
            client = await McpClient.CreateAsync(transport, new McpClientOptions { ProtocolVersion = protocolVersion });
            await body(client);
        }
        catch (Exception error) { primary = error; throw; }
        finally
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var cleanupErrors = new List<string>();
            void Attempt(Action action) { try { action(); } catch (Exception error) { cleanupErrors.Add(error.GetType().Name); } }
            Attempt(stop.Cancel);
            // Closing both directions also unblocks server writes that deliberately
            // use CancellationToken.None. Cancellation alone is insufficient.
            foreach (var pipe in new Stream[] { toServer, serverIn, toClient, clientIn }) Attempt(pipe.Dispose);
            async Task ObserveServer()
            {
                try { await server; }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            }
            var cleanup = new List<Task> { ObserveServer() };
            try
            {
                if (client is not null) cleanup.Add(client.DisposeAsync().AsTask());
                else if ((object)transport is IAsyncDisposable asyncTransport) cleanup.Add(asyncTransport.DisposeAsync().AsTask());
                else if ((object)transport is IDisposable disposableTransport) cleanup.Add(Task.Run(disposableTransport.Dispose));
            }
            catch (Exception error) { cleanupErrors.Add(error.GetType().Name); }
            try
            {
                var all = Task.WhenAll(cleanup);
                try { await all.WaitAsync(TimeSpan.FromMilliseconds(Math.Max(1, 5000 - clock.ElapsedMilliseconds))); }
                finally { if (!all.IsCompleted) _ = all.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously); }
            }
            catch (Exception error) { cleanupErrors.Add(error.GetType().Name); }
            finally
            {
                if (server.IsCompleted) stop.Dispose();
                else _ = server.ContinueWith(task => { _ = task.Exception; stop.Dispose(); }, TaskContinuationOptions.ExecuteSynchronously);
            }
            if (primary is not null || cleanupErrors.Count > 0)
            {
                try { output.WriteLine(capture.Describe()); output.WriteLine("Cleanup: " + string.Join(",", cleanupErrors)); }
                catch (Exception error) { cleanupErrors.Add("DiagnosticOutput:" + error.GetType().Name); }
            }
            if (primary is null && cleanupErrors.Count > 0) throw new InvalidOperationException("MCP fixture cleanup failed: " + string.Join(",", cleanupErrors));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2026-07-28")]
    [InlineData("2025-11-25")]
    public async Task Official_client_uses_restricted_discovery_reads_and_denials(string? version)
    {
        using var directory = new TestDir();
        string file = directory.File("read.txt", "owned restricted fixture");
        using var policy = new McpAccessPolicy([directory.Path]);
        await WithClient(version, async client =>
        {
            var tools = await client.ListToolsAsync();
            Assert.Equal(3, tools.Count);
            var read = await client.CallToolAsync("ctxdrop_extract_context", new Dictionary<string, object?> { ["paths"] = new[] { file } });
            Assert.NotEqual(true, read.IsError);
            Assert.Contains("owned restricted fixture", Assert.IsType<TextContentBlock>(Assert.Single(read.Content)).Text);
            var denied = await client.CallToolAsync("ctxdrop_run_action", new Dictionary<string, object?> { ["paths"] = new[] { file }, ["action"] = "text.to.txt" });
            Assert.True(denied.IsError);
            Assert.Contains("operation_not_allowed", Assert.IsType<TextContentBlock>(Assert.Single(denied.Content)).Text);
        }, policy);
    }

    [Theory]
    [InlineData(null)]           // the SDK's own preference
    [InlineData("2026-07-28")]
    [InlineData("2025-11-25")]
    [InlineData("2024-11-05")]
    public async Task The_official_client_negotiates_and_lists_the_same_tools(string? version) =>
        await WithClient(version, async client =>
        {
            Assert.Contains(client.NegotiatedProtocolVersion, McpServer.ModernProtocolVersions.Concat(McpServer.SupportedProtocolVersions));
            Assert.Equal("ctxdrop", client.ServerInfo?.Name);
            var tools = await client.ListToolsAsync();
            var extract = Assert.Single(tools, tool => tool.Name == "ctxdrop_extract_context");
            Assert.Contains("Review it before sharing", extract.Description);
            Assert.Contains(tools, tool => tool.Name == "ctxdrop_run_action");
        });

    [Fact]
    public async Task The_official_client_can_call_a_tool()
    {
        using var dir = new TestDir();
        var file = Path.Combine(dir.Path, "a.md");
        File.WriteAllText(file, "# Title\n\nBody text.\n");
        await WithClient(null, async client =>
        {
            var r = await client.CallToolAsync("ctxdrop_extract_context", new Dictionary<string, object?> { ["paths"] = new[] { file } });
            Assert.NotEqual(true, r.IsError);
            var text = Assert.IsType<TextContentBlock>(Assert.Single(r.Content)).Text;
            Assert.Contains("ctxdrop.context/1", text);
            Assert.Contains("Body text.", text);
        });
    }

    [Fact]
    public async Task Official_client_discovers_and_runs_footer_only_Parquet_inspection()
    {
        using var dir = new TestDir();
        var input = await ParquetInspectionTests.WriteFixture(dir);
        var source = await File.ReadAllBytesAsync(input);
        var other = dir.File("not-parquet.parquet", "not a Parquet file"u8.ToArray());
        await WithClient(null, async client =>
        {
            string[] paths = [input, other];
            var request = new Dictionary<string, object?> { ["paths"] = paths };
            var listed = await client.CallToolAsync("ctxdrop_list_actions", request);
            Assert.NotEqual(true, listed.IsError);
            var list = System.Text.Json.Nodes.JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(listed.Content)).Text)!;
            var entry = Assert.Single(list["actions"]!.AsArray(), a => (string?)a?["id"] == ParquetInspectionTests.Id)!;
            Assert.Equal(input, (string?)Assert.Single(entry["applies_to"]!.AsArray()));
            request["action"] = ParquetInspectionTests.Id;
            request["output_dir"] = dir.Path;
            var run = await client.CallToolAsync("ctxdrop_run_action", request);
            Assert.NotEqual(true, run.IsError);
            var result = System.Text.Json.Nodes.JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(run.Content)).Text)!;
            Assert.True((bool?)result["ok"]);
            Assert.Equal(other, (string?)Assert.Single(result["not_applicable"]!.AsArray()));
            string report = (string)Assert.Single(result["outputs"]!.AsArray())!;
            ParquetInspectionTests.AssertReport(await File.ReadAllTextAsync(report));
            Assert.Equal(source, await File.ReadAllBytesAsync(input));
        });
    }

    [Fact]
    public async Task Official_client_lists_then_runs_native_txt_to_markdown()
    {
        using var dir = new TestDir();
        var source = "# [literal](https://example.invalid)\r\n猫 🐈";
        var bytes = new byte[] { 0xef, 0xbb, 0xbf }.Concat(System.Text.Encoding.UTF8.GetBytes(source)).ToArray();
        var input = dir.File("example.txt", bytes);
        var other = dir.File("ignore.md", "not a TXT input"u8.ToArray());
        var existing = dir.File("example.md", "keep me"u8.ToArray());
        await WithClient(null, async client =>
        {
            var files = new[] { input, other };
            var list = await client.CallToolAsync("ctxdrop_list_actions", new Dictionary<string, object?> { ["paths"] = files });
            Assert.NotEqual(true, list.IsError);
            var listed = System.Text.Json.Nodes.JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(list.Content)).Text)!;
            var route = Assert.Single(listed["actions"]!.AsArray(), a => (string?)a?["id"] == "text.txt.md")!;
            Assert.Equal(input, Assert.Single(route["applies_to"]!.AsArray())!.GetValue<string>());
            Assert.Equal("no", (string?)route["needs_ffmpeg"]);
            var call = new Dictionary<string, object?> { ["paths"] = files, ["action"] = (string?)route["id"] };
            var preview = await client.CallToolAsync("ctxdrop_plan_action", call);
            Assert.NotEqual(true, preview.IsError);
            var plan = System.Text.Json.Nodes.JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(preview.Content)).Text)!;
            Assert.True(plan["dry_run"]!.GetValue<bool>());
            Assert.Equal(Path.Combine(dir.Path, "example_2.md"), (string?)plan["groups"]![0]!["example_output"]);
            Assert.Equal(other, (string?)Assert.Single(plan["not_applicable"]!.AsArray()));
            Assert.False(File.Exists(Path.Combine(dir.Path, "example_2.md")));
            var run = await client.CallToolAsync("ctxdrop_run_action", call);
            Assert.NotEqual(true, run.IsError);
            var result = System.Text.Json.Nodes.JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(run.Content)).Text)!;
            Assert.True(result["ok"]!.GetValue<bool>());
            Assert.Equal(other, Assert.Single(result["not_applicable"]!.AsArray())!.GetValue<string>());
            var output = Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
            Assert.Equal(Path.Combine(dir.Path, "example_2.md"), output);
            var fence = new string((char)96, 3);
            Assert.Equal(fence + "\n# [literal](https://example.invalid)\n猫 🐈\n" + fence + "\n",
                await File.ReadAllTextAsync(output));
            Assert.Equal("keep me", await File.ReadAllTextAsync(existing));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(input));
        });
    }


    [Theory]
    [InlineData("rtf")]
    [InlineData("docx")]
    [InlineData("html")]
    [InlineData("pdf")]
    public async Task Official_client_lists_and_runs_native_txt_document_routes(string extension)
    {
        using var dir = new TestDir();
        var input = dir.File("example.txt", "Caf\u00e9 and a tab:\tend"u8.ToArray());
        var other = dir.File("other.md", "# not plain TXT"u8.ToArray());
        var existing = dir.File("example." + extension, "keep me"u8.ToArray());
        var id = "text.txt." + extension;
        await WithClient(null, async client =>
        {
            var files = new[] { input, other };
            var list = await client.CallToolAsync("ctxdrop_list_actions", new Dictionary<string, object?> { ["paths"] = files });
            Assert.NotEqual(true, list.IsError);
            var listed = System.Text.Json.Nodes.JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(list.Content)).Text)!;
            var route = Assert.Single(listed["actions"]!.AsArray(), a => (string?)a?["id"] == id)!;
            Assert.Equal(input, Assert.Single(route["applies_to"]!.AsArray())!.GetValue<string>());
            Assert.False(route["needs_libreoffice"]!.GetValue<bool>());
            var run = await client.CallToolAsync("ctxdrop_run_action", new Dictionary<string, object?>
            {
                ["paths"] = files, ["action"] = (string?)route["id"]
            });
            Assert.NotEqual(true, run.IsError);
            var result = System.Text.Json.Nodes.JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(run.Content)).Text)!;
            Assert.True(result["ok"]!.GetValue<bool>());
            Assert.Equal(other, Assert.Single(result["not_applicable"]!.AsArray())!.GetValue<string>());
            var output = Assert.Single(result["outputs"]!.AsArray())!.GetValue<string>();
            Assert.Equal(Path.Combine(dir.Path, "example_2." + extension), output);
            if (extension == "docx") PlainTextDocx.VerifyStaged(output, default);
            else if (extension == "rtf") Assert.StartsWith(@"{\rtf1", await File.ReadAllTextAsync(output));
            else if (extension == "html") Assert.StartsWith("<!doctype html>", await File.ReadAllTextAsync(output));
            else
            {
                using var pdf = UglyToad.PdfPig.PdfDocument.Open(output);
                Assert.Contains("Caf\u00e9", pdf.GetPage(1).Text);
            }
            Assert.Equal("keep me", await File.ReadAllTextAsync(existing));
        });
    }

    [Theory]
    [InlineData("text.csv.tsv", "csv", "tsv", "item,value\nnote,001\n", "item\tvalue\nnote\t001\n")]
    [InlineData("text.tsv.csv", "tsv", "csv", "item\tvalue\nnote\t001\n", "item,value\r\nnote,001\r\n")]
    [InlineData("text.json.yaml", "json", "yaml", "{\"value\":9007199254740993}", "9007199254740993")]
    [InlineData("text.yaml.json", "yml", "json", "number: 9007199254740993\nliteral: 'true'\n", "9007199254740993")]
    public async Task Official_client_lists_and_runs_native_data_conversions(
        string id, string inputExt, string outputExt, string inputText, string expected)
    {
        using var dir = new TestDir();
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(inputText);
        var input = dir.File("example." + inputExt, bytes);
        var other = dir.File("skip.txt", "not data"u8.ToArray());
        var keep = dir.File("example." + outputExt, "do not replace"u8.ToArray());
        await WithClient(null, async client =>
        {
            var list = await client.CallToolAsync("ctxdrop_list_actions", new Dictionary<string, object?> { ["paths"] = new[] { input, other } });
            Assert.NotEqual(true, list.IsError);
            var listed = System.Text.Json.Nodes.JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(list.Content)).Text)!;
            var route = Assert.Single(listed["actions"]!.AsArray(), a => (string?)a?["id"] == id)!;
            Assert.Equal(input, Assert.Single(route["applies_to"]!.AsArray())!.GetValue<string>());
            var run = await client.CallToolAsync("ctxdrop_run_action", new Dictionary<string, object?>
            {
                ["paths"] = new[] { input, other },
                ["action"] = id
            });
            Assert.NotEqual(true, run.IsError);
            var saved = System.Text.Json.Nodes.JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(run.Content)).Text)!;
            Assert.True(saved["ok"]!.GetValue<bool>());
            Assert.Equal(other, Assert.Single(saved["not_applicable"]!.AsArray())!.GetValue<string>());
            var output = Assert.Single(saved["outputs"]!.AsArray())!.GetValue<string>();
            Assert.Equal(Path.Combine(dir.Path, "example_2." + outputExt), output);
            Assert.Contains(expected, await File.ReadAllTextAsync(output));
            Assert.Equal("do not replace", await File.ReadAllTextAsync(keep));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(input));
        });
    }

    [Theory]
    [MemberData(nameof(OfflineDataBatchTests.Cases), MemberType = typeof(OfflineDataBatchTests))]
    public async Task Official_client_runs_offline_action_batch(
        string id, string inputExt, string outputExt, string source, string expected)
    {
        using var dir = new TestDir();
        byte[] inputBytes = [0xef, 0xbb, 0xbf, .. System.Text.Encoding.UTF8.GetBytes(source)];
        string input;
        if (inputExt == "xlsx")
        {
            input = Path.Combine(dir.Path, "rows.xlsx");
            SpreadsheetCsv.Write(input, [["code", "label"], ["001", "=1+1"]], default);
            inputBytes = await File.ReadAllBytesAsync(input);
        }
        else input = dir.File("rows." + inputExt, inputBytes);

        var keep = dir.File("rows." + outputExt, "existing output"u8.ToArray());
        var foreign = dir.File("unrelated.txt", "not data"u8.ToArray());
        await WithClient(null, async client =>
        {
            var paths = new[] { input, foreign };
            var list = await client.CallToolAsync("ctxdrop_list_actions", new Dictionary<string, object?> { ["paths"] = paths });
            Assert.NotEqual(true, list.IsError);
            var listed = System.Text.Json.Nodes.JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(list.Content)).Text)!;
            var route = Assert.Single(listed["actions"]!.AsArray(), row => (string?)row?["id"] == id)!;
            Assert.Equal(input, Assert.Single(route["applies_to"]!.AsArray())!.GetValue<string>());
            Assert.False(route["needs_libreoffice"]!.GetValue<bool>());

            var call = await client.CallToolAsync("ctxdrop_run_action", new Dictionary<string, object?>
                { ["paths"] = paths, ["action"] = id });
            Assert.NotEqual(true, call.IsError);
            var saved = System.Text.Json.Nodes.JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(call.Content)).Text)!;
            Assert.True(saved["ok"]!.GetValue<bool>(), saved.ToJsonString());
            Assert.Equal(foreign, Assert.Single(saved["not_applicable"]!.AsArray())!.GetValue<string>());
            string output = Assert.Single(saved["outputs"]!.AsArray())!.GetValue<string>();
            Assert.Equal(Path.Combine(dir.Path, "rows_2." + outputExt), output);
            if (outputExt == "xlsx")
                Assert.Equal(new[] { "001", "=1+1" }, SpreadsheetCsv.Read(output, default)[1]);
            else if (outputExt == "sqlite")
            {
                Assert.Equal(new[] { "ok" }, Assert.Single(CsvSqliteTests.Query(output, "PRAGMA integrity_check")));
                Assert.Equal(new[] { "001", "=1+1", "text" }, Assert.Single(CsvSqliteTests.Query(output, "SELECT code,label,typeof(code) FROM data")));
            }
            else if (inputExt == "xlsx" && (outputExt is "json" or "jsonl"))
            {
                using var json = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(output));
                var record = outputExt == "json" ? Assert.Single(json.RootElement.EnumerateArray()) : json.RootElement;
                Assert.Equal("001", record.GetProperty("code").GetString());
                Assert.Equal("=1+1", record.GetProperty("label").GetString());
            }
            else
                Assert.Contains(expected, await File.ReadAllTextAsync(output));
            Assert.Equal("existing output", await File.ReadAllTextAsync(keep));
            Assert.Equal(inputBytes, await File.ReadAllBytesAsync(input));
            Assert.Equal(4, Directory.GetFiles(dir.Path).Length);
        });
    }
}
