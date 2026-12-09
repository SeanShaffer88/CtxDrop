# Packaging

## PortableApps portable

Each release attaches `CtxDropPortable_<version>.paf.exe`, a PortableApps.com Format
installer of the published `CtxDrop.exe`, built from the tree source in `paf/` (app info,
the launcher configuration, the upgrade rule that preserves `Data`).

The build runs on the shared PortableApps tools from the DevTools repo
(`SeanShaffer88/DevTools`, folder `portableapps/tools`): `build-paf.ps1` builds,
`check-package.py` checks, and `tools-manifest.json` pins the PortableApps tool versions
the build checks against. `make-portable.ps1` downloads the three files at the DevTools
commit pinned in `portableapps.json` on every build and runs them as-is; this repo keeps
no copy of them and edits none. The shared build runs the preflight in release mode
before it builds, and reads the built `.paf.exe` back (the compiled-in banner, the PE
icon frames, the Data rule) before it passes. DevTools portableapps docs/24 records why
the build is shared.

`make-portable.ps1` does the CtxDrop parts: it takes the PortableApps.com Installer and
Launcher packages (pinned by size and SHA-256 in `portableapps.json`) out of their
packages with 7-Zip, stages the tree from `paf/` with the payload, the app icon and
`help.html`, stamps the version, and hands the tree to the shared build as per-project
config (the tree folder, the two tool folders, the banner, the icon). The custom
installer banner is `paf-installer-banner.bmp`. The build machine needs Python 3 on
PATH for the preflight; CI sets it up.

To move to newer shared tools, set the DevTools commit in `portableapps.json` to the
new commit and check the build on a pull request; CI proof-builds the real `.paf.exe`
on every pull request. There is no portable zip or 7z.

## MCP bundle

Each release attaches `CtxDrop-<version>-mcp.mcpb`, an MCP bundle for clients that install `.mcpb`
files. `tools/package.ps1` builds it from `mcpb/manifest.json` plus `server/CtxDrop.exe`, setting the
manifest's version to the release's.

CtxDrop isn't published to the MCP Registry or other directories.
