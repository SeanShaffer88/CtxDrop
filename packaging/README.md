# Packaging

## MCP bundle

Each release attaches `CtxDrop-<version>-mcp.mcpb`, an MCP bundle for clients that install `.mcpb`
files. `tools/package.ps1` builds it from `mcpb/manifest.json` plus `server/CtxDrop.exe`, setting the
manifest's version to the release's.

CtxDrop isn't published to the MCP Registry or other directories.
