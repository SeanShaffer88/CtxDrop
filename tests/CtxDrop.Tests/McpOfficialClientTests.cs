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
public class McpOfficialClientTests
{
    static async Task WithClient(string? protocolVersion, Func<McpClient, Task> body)
    {
        // Two one-way pipes: client → server and server → client.
        using var toServer = new AnonymousPipeServerStream(PipeDirection.Out);
        using var serverIn = new AnonymousPipeClientStream(PipeDirection.In, toServer.ClientSafePipeHandle);
        using var toClient = new AnonymousPipeServerStream(PipeDirection.Out);
        using var clientIn = new AnonymousPipeClientStream(PipeDirection.In, toClient.ClientSafePipeHandle);
        using var stop = new CancellationTokenSource();
        var server = Task.Run(() => McpServer.RunAsync(serverIn, toClient, new Settings(), stop.Token));

        var transport = new StreamClientTransport(toServer, clientIn);
        await using (var client = await McpClient.CreateAsync(transport, new McpClientOptions { ProtocolVersion = protocolVersion }))
            await body(client);

        stop.Cancel();
        toServer.Dispose();
        await Task.WhenAny(server, Task.Delay(5000));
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
}
