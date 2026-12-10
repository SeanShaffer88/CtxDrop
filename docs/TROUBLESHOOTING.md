# Troubleshooting

## "Windows protected your PC" (SmartScreen)

CtxDrop is unsigned, so SmartScreen warns on first run. Click
**More info -> Run anyway**, or verify the SHA-256 against the checksums on
the release page:

```powershell
Get-FileHash .\CtxDrop.exe -Algorithm SHA256
```

## Nothing happens when I drop files

- Check the drop target is running: look for the floating CtxDrop target.
- If you dropped onto an admin (elevated) window, Windows blocks drops from a
  non-elevated process. Run CtxDrop as admin too, or drop onto a normal window.
- Check the log at `%LOCALAPPDATA%\CtxDrop\ctxdrop.log`.

## "FFmpeg not found" / "LibreOffice is not installed"

Run `CtxDrop.exe deps` to see every pack and tool and what is missing.
FFmpeg: pick any action marked "needs FFmpeg" and CtxDrop offers the one-click
download (pinned build, SHA-256 verified). LibreOffice is never downloaded by
CtxDrop (~350 MB): install it yourself, e.g.
`winget install TheDocumentFoundation.LibreOffice`, or set `officePath` in
`config.json`. Optional tools (Pandoc, 7-Zip, ...) are located on PATH or via
`dependencyPaths` in `config.json`.

## Long path errors (>260 chars)

Enable long paths in Windows:

```powershell
Set-ItemProperty -Path 'HKLM:\SYSTEM\CurrentControlSet\Control\FileSystem' `
  -Name LongPathsEnabled -Value 1
```

## Output goes to Documents\CtxDrop Output instead of next to the source

That is intentional: the source folder was read-only (Program Files, a network
share, a mounted ISO). Move the file to a writable folder or change
`outputLocation` in Settings.

## A pack's actions are missing

Check `enabledPacks` / `disabledPacks` in `config.json` - a disabled pack hides
its actions. Delete those keys to return to the default (all packs on).

## Where are logs?

`%LOCALAPPDATA%\CtxDrop\ctxdrop.log` - attach it to bug reports (redact paths
as needed). In portable mode the log sits next to `CtxDrop.exe`.
