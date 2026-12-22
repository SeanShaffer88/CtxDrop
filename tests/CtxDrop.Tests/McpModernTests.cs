using System.Text;
using System.Text.Json.Nodes;

namespace CtxDrop.Tests;

public sealed class McpModernTests
{
    const string VersionKey = "io.modelcontextprotocol/protocolVersion";
    const string CapsKey = "io.modelcontextprotocol/clientCapabilities";
    static JsonObject Metadata(string version = "2026-07-28") => new() { [VersionKey] = version, [CapsKey] = new JsonObject() };
    static JsonObject Request(JsonNode id, string method, JsonObject? metadata = null, JsonObject? parameters = null)
    {
        parameters ??= new JsonObject(); if (metadata is not null) parameters["_meta"] = metadata;
        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = parameters };
    }
    static JsonObject LegacyInitialize(string id = "init") => Request(JsonValue.Create(id)!, "initialize", parameters: new JsonObject { ["protocolVersion"] = "2025-11-25" });
    static async Task<JsonObject[]> Wire(params JsonObject[] messages)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(string.Join('\n', messages.Select(m => m.ToJsonString())) + "\n"));
        using var output = new MemoryStream(); var settings = Make.Settings(); settings.PluginDirectory = "";
        await McpServer.RunAsync(input, output, settings, CancellationToken.None);
        return Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!.AsObject()).ToArray();
    }
    static JsonObject Find(IEnumerable<JsonObject> messages, string id) => messages.Single(m => m["id"]!.ToJsonString() == id);

    [Fact]
    public async Task Modern_discovery_and_inline_tools_need_no_handshake()
    {
        var messages = await Wire(Request(JsonValue.Create("discover")!, "server/discover", Metadata()), Request(JsonValue.Create(17)!, "tools/list", Metadata()));
        var discovery = Find(messages, "\"discover\"")["result"]!;
        Assert.Equal("complete", discovery["resultType"]!.GetValue<string>());
        Assert.Equal(0, discovery["ttlMs"]!.GetValue<int>());
        Assert.Equal("private", discovery["cacheScope"]!.GetValue<string>());
        Assert.Equal("ctxdrop", discovery["_meta"]!["io.modelcontextprotocol/serverInfo"]!["name"]!.GetValue<string>());
        Assert.NotNull(discovery["capabilities"]!["tools"]); Assert.Null(discovery["capabilities"]!["resources"]);
        Assert.Equal(McpServer.ModernProtocolVersions.Concat(McpServer.SupportedProtocolVersions), discovery["supportedVersions"]!.AsArray().Select(v => v!.GetValue<string>()));
        var listed = Find(messages, "17")["result"]!;
        Assert.Equal("complete", listed["resultType"]!.GetValue<string>()); Assert.NotEmpty(listed["tools"]!.AsArray());
        Assert.Equal("2025-11-25", McpServer.SupportedProtocolVersions[0]);
        var direct = await Wire(Request(JsonValue.Create("inline")!, "tools/list", Metadata()));
        Assert.NotNull(direct.Single()["result"]?["tools"]);
    }

    [Fact]
    public async Task Discovery_always_requires_modern_metadata_and_modern_requests_never_initialize_legacy_state()
    {
        var replies = await Wire(LegacyInitialize(), Request(JsonValue.Create(2)!, "server/discover"), Request(JsonValue.Create(3)!, "server/discover", Metadata()));
        Assert.Equal(-32602, Find(replies, "2")["error"]!["code"]!.GetValue<int>());
        Assert.Equal("complete", Find(replies, "3")["result"]!["resultType"]!.GetValue<string>());
        replies = await Wire(Request(JsonValue.Create(4)!, "initialize", Metadata()), Request(JsonValue.Create(5)!, "tools/list"));
        Assert.Equal(-32601, Find(replies, "4")["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, Find(replies, "5")["error"]!["code"]!.GetValue<int>());
        await Assert.ThrowsAnyAsync<Exception>(() => McpServer.HandleAsync("server/discover", new JsonObject(), Make.Settings(), CancellationToken.None));
    }

    [Fact]
    public async Task Modern_metadata_is_not_cached_and_legacy_initialization_is_independent()
    {
        var first = Metadata(); first["io.modelcontextprotocol/clientInfo"] = new JsonObject { ["name"] = "first", ["version"] = "1" };
        first[CapsKey] = new JsonObject { ["extensions"] = new JsonObject { ["fixture/capability"] = new JsonObject() } };
        var replies = await Wire(Request(JsonValue.Create(1)!, "server/discover", first), Request(JsonValue.Create(2)!, "tools/list"), LegacyInitialize(),
            Request(JsonValue.Create("legacy")!, "tools/list"), Request(JsonValue.Create("modern")!, "tools/list", Metadata()),
            Request(JsonValue.Create(3)!, "tools/list", new JsonObject { ["io.modelcontextprotocol/clientInfo"] = new JsonObject() }));
        Assert.Equal(-32602, Find(replies, "2")["error"]!["code"]!.GetValue<int>());
        Assert.Null(Find(replies, "\"legacy\"")["result"]!["resultType"]);
        Assert.Null(Find(replies, "\"legacy\"")["result"]!["_meta"]);
        Assert.Equal("complete", Find(replies, "\"modern\"")["result"]!["resultType"]!.GetValue<string>());
        Assert.Equal(-32602, Find(replies, "3")["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Missing_or_malformed_per_request_fields_are_invalid_even_after_legacy_initialize()
    {
        var invalid = new JsonObject?[] { null, new(), new() { [VersionKey] = true, [CapsKey] = new JsonObject() },
            new() { [VersionKey] = "2026-07-28" }, new() { [CapsKey] = new JsonObject() }, new() { [VersionKey] = "2026-07-28", [CapsKey] = new JsonArray() } };
        int id = 10;
        foreach (var metadata in invalid)
        {
            var replies = await Wire(Request(JsonValue.Create(id++)!, "tools/list", metadata));
            Assert.Equal(-32602, replies.Single()["error"]!["code"]!.GetValue<int>());
        }
        var badType = Request(JsonValue.Create(2)!, "tools/list"); badType["params"]!["_meta"] = "wrong";
        var legacyReplies = await Wire(LegacyInitialize(), badType, Request(JsonValue.Create(3)!, "tools/list", new JsonObject { [VersionKey] = "2026-07-28", [CapsKey] = false }));
        Assert.Equal(-32602, Find(legacyReplies, "2")["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, Find(legacyReplies, "3")["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task Unsupported_version_error_carries_supported_and_requested_and_preserves_id()
    {
        var replies = await Wire(LegacyInitialize(), Request(JsonValue.Create("wrong-version")!, "tools/list", Metadata("1900-01-01")));
        var error = Find(replies, "\"wrong-version\"")["error"]!;
        Assert.Equal(-32022, error["code"]!.GetValue<int>()); Assert.Equal("1900-01-01", error["data"]!["requested"]!.GetValue<string>());
        Assert.Contains("2026-07-28", error["data"]!["supported"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.Contains("2025-11-25", error["data"]!["supported"]!.AsArray().Select(v => v!.GetValue<string>()));
    }

    [Fact]
    public async Task Modern_tool_error_is_still_a_complete_result_and_public_legacy_api_stays_legacy()
    {
        var replies = await Wire(Request(JsonValue.Create(7)!, "tools/call", Metadata(), new JsonObject
        { ["name"] = "ctxdrop_run_action", ["arguments"] = new JsonObject { ["action"] = "image.thumb", ["paths"] = new JsonArray("relative.png") } }));
        var result = replies.Single()["result"]!;
        Assert.True(result["isError"]!.GetValue<bool>()); Assert.Equal("complete", result["resultType"]!.GetValue<string>());
        var legacy = await McpServer.HandleAsync("ping", new JsonObject(), Make.Settings(), CancellationToken.None);
        Assert.Empty(legacy);
    }

    [Fact]
    public async Task A_canceled_request_emits_neither_internal_error_response_nor_failure_log()
    {
        var request = Request(JsonValue.Create("cancel-me")!, "fixture/block", Metadata());
        var notification = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/cancelled", ["params"] = new JsonObject { ["requestId"] = "cancel-me" } };
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(request.ToJsonString() + "\n" + notification.ToJsonString() + "\n"));
        using var output = new MemoryStream(); using var directory = new TestDir();
        string log = Path.Combine(directory.Path, "protocol.log"); var previous = Log.PathOverrideForTests.Value; Log.PathOverrideForTests.Value = log;
        try
        {
            await McpServer.RunAsync(input, output, Make.Settings(), CancellationToken.None, async (_, _, _, token) =>
            { await Task.Delay(Timeout.InfiniteTimeSpan, token); return new JsonObject(); });
            Assert.Equal(0, output.Length);
            Assert.DoesNotContain("MCP fixture/block", await File.ReadAllTextAsync(log));
            Assert.DoesNotContain("MCP shutdown", await File.ReadAllTextAsync(log));
        }
        finally { Log.PathOverrideForTests.Value = previous; }
    }
}
