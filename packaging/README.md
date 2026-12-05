# Packaging for directories

Nothing here is submitted automatically.

## winget

`winget/manifests/s/SeanShaffer88/CtxDrop/<version>/` holds the three manifests (version, installer,
en-US locale) for the release of that version, with the installer's real URL and SHA-256.
Check them with `winget validate --manifest <folder>`, and test the install with
`winget install --manifest <folder>` (this needs `winget settings --enable LocalManifestFiles`, run as admin).

To submit, open a pull request that adds the folder to the same path in
[microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs), or run
`wingetcreate submit <folder>`. For later versions, `wingetcreate update SeanShaffer88.CtxDrop
--version <v> --urls <Setup.exe URL> --submit` copies the rest.

Silent installs pass `--optional none`, so winget never starts the FFmpeg download.
Installers built with CrimsonInstall v0.10+ also register a `QuietUninstallString`, which
`winget uninstall` uses.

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
