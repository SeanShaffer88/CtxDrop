# Packaging for directories

Nothing here is submitted automatically.

## MCP Registry

Each release attaches `CtxDrop-<version>-mcp.mcpb`, an MCP bundle (`manifest.json` from `mcpb/`
plus `server/CtxDrop.exe`). `tools/package.ps1` also writes `dist/server.json`, which points at
that asset with its SHA-256. The workflow keeps that file in the build artifacts.

To publish one version, after its release is up:

```powershell
mcp-publisher login github
mcp-publisher publish dist/server.json
```

`mcp-publisher` comes from the
[registry releases](https://github.com/modelcontextprotocol/registry/releases). The name
`io.github.SeanShaffer88/ctxdrop` must belong to the GitHub account that logs in. The asset URL
must contain "mcp", which the file name does.
