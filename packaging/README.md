# Packaging

## PortableApps portable

Each release attaches `CtxDropPortable_<version>.paf.exe`, a PortableApps.com Format
installer built by `build-paf.ps1` from the tree source in `paf/` (app info, the launcher
configuration, the upgrade rule that preserves `Data`) plus the published `CtxDrop.exe`.
The PortableApps.com Installer and Launcher are pinned by size and SHA-256 in
`portableapps.json`. The custom installer banner is `paf-installer-banner.bmp`; it is
wired into the built package through the installer wizard's own branding files, and the
build reads the banner, icons and launcher configuration back out of the built
`.paf.exe` before it ships. There is no portable zip or 7z.

## MCP bundle

Each release attaches `CtxDrop-<version>-mcp.mcpb`, an MCP bundle for clients that install `.mcpb`
files. `tools/package.ps1` builds it from `mcpb/manifest.json` plus `server/CtxDrop.exe`, setting the
manifest's version to the release's.

CtxDrop isn't published to the MCP Registry or other directories.
