using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>Ready-to-paste MCP client configuration for this CtxDrop.exe (see docs/AI.md).</summary>
public static class AiSetup
{
    public const string GuideUrl = "https://github.com/SeanShaffer88/CtxDrop/blob/main/docs/AI.md";

    public static string ClaudeCode(string exe) => $"claude mcp add ctxdrop -- \"{exe}\" mcp";

    public static string McpJson(string exe) =>
        "{\n  \"mcpServers\": {\n    \"ctxdrop\": {\n      \"command\": " + JsonSerializer.Serialize(exe) + ",\n      \"args\": [\"mcp\"]\n    }\n  }\n}";

    /// <summary>TOML literal strings ('…') keep backslashes as-is; fall back to a basic string if the path has a quote.</summary>
    public static string CodexToml(string exe)
    {
        var value = exe.Contains('\'') ? JsonSerializer.Serialize(exe) : $"'{exe}'";
        return $"[mcp_servers.ctxdrop]\ncommand = {value}\nargs = [\"mcp\"]";
    }
}
