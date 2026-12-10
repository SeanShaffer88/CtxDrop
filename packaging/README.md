# Packaging

## PortableApps portable

Each release has the file `CtxDropPortable_<version>.paf.exe`. This is a PortableApps.com
Format installer of the published `CtxDrop.exe`. The build makes it from the tree source
in `paf/` (the app information, the launcher configuration, and the upgrade rule that
keeps `Data`).

The build uses the shared PortableApps tools from the DevTools repo
(`SeanShaffer88/DevTools`, folder `portableapps/tools`):

- `build-paf.ps1` builds the package.
- `check-package.py` checks the package.
- `tools-manifest.json` sets the versions of the PortableApps tools that the build checks against.

On each build, `make-portable.ps1` downloads these three files at the DevTools commit that
`portableapps.json` sets, and runs them without changes. This repo does not keep a copy
of them and does not change them. Before the shared build starts, it runs the preflight
in release mode. After the build, it reads the `.paf.exe` again (the banner, the PE icon
frames, the Data rule) before it passes. DevTools portableapps docs/24 tells why the
build is shared.

`make-portable.ps1` does the CtxDrop steps:

1. It extracts the PortableApps.com Installer and Launcher packages with 7-Zip.
   `portableapps.json` sets their size and SHA-256 value.
2. It puts the tree from `paf/` together with the payload, the app icon and `help.html`.
3. It writes the version.
4. It gives the tree to the shared build, with the project settings (the tree folder,
   the two tool folders, the banner, the icon).

The custom installer banner is `paf-installer-banner.bmp`. For the preflight, the build
computer needs Python 3 on PATH. CI installs it.

To use newer shared tools, set the new DevTools commit in `portableapps.json`, then check
the build on a pull request. On each pull request, CI builds the real `.paf.exe` as a
check. There is no portable zip or 7z file.

## MCP bundle

Each release has the file `CtxDrop-<version>-mcp.mcpb`. This is an MCP bundle for clients that install
`.mcpb` files. `tools/package.ps1` builds it from `mcpb/manifest.json` and `server/CtxDrop.exe`, and sets
the version in the manifest to the release version.

CtxDrop is not in the MCP Registry or in other directories.
