# Troubleshooting

## "Windows protected your PC" (SmartScreen)

SmartScreen can show a warning the first time you run CtxDrop. Download only from the
[official GitHub release](https://github.com/SeanShaffer88/CtxDrop/releases/latest) and match the
downloaded file's SHA-256 against the published `SHA256SUMS` for that release. For example,
replace the file name below with your downloaded package:

```powershell
Get-FileHash -Algorithm SHA256 "CtxDrop-v1.11.0-x64-Setup.msi"
```

A matching checksum establishes integrity against the published file, not independent publisher
authentication. Do not bypass warnings automatically. Stop if the source or downloaded file
cannot be verified. Review [Microsoft's SmartScreen guidance](https://support.microsoft.com/en-us/windows/security/windows-security/app-browser-control-in-the-windows-security-app).

## Nothing occurs when I drop files

- Make sure that the drop target runs. Look for the floating CtxDrop target.
- If you dropped the files on a window that runs as administrator (elevated),
  Windows stops drops from a process that is not elevated. Run CtxDrop as
  administrator too, or drop the files on a normal window.
- Check [Where are the logs?](#where-are-the-logs).

## "FFmpeg not found" / "LibreOffice is not installed"

To see all packs and tools, and which are missing, run `CtxDrop.exe deps`.

- **FFmpeg**: choose an action with the mark "needs FFmpeg". CtxDrop then offers
  a one-click download (a known build, with a SHA-256 check).
- **LibreOffice**: CtxDrop never downloads it (~350 MB). Install it yourself,
  for example with `winget install TheDocumentFoundation.LibreOffice`, or set
  `officePath` in `config.json`.
- **Optional tools** (Pandoc, 7-Zip, ...): CtxDrop finds them on PATH or through
  `dependencyPaths` in `config.json`.

## Long path errors (>260 characters)

Turn on long paths in Windows:

```powershell
Set-ItemProperty -Path 'HKLM:\SYSTEM\CurrentControlSet\Control\FileSystem' `
  -Name LongPathsEnabled -Value 1
```

## The output goes to Documents\CtxDrop Output, not next to the source

This is correct behavior. CtxDrop cannot write to the source folder (for example
Program Files, a network share or a mounted ISO). Move the file to a folder that
you can write to, or change `outputLocation` in Settings.

## The actions of a pack are missing

Look at `enabledPacks` / `disabledPacks` in `config.json`. When a pack is
disabled, its actions do not show. To go back to the default (all packs on),
delete those keys.

## Where are the logs?

- Windows MSI: `%LOCALAPPDATA%\CtxDrop\run.log`.
- PortableApps: `Data\run.log` under the portable package folder.
- Standalone portable archive: `run.log` beside the executable you ran.

For a bug report, give the CtxDrop version, action name or ID, and error code if shown. If a log excerpt helps, review it and remove private paths, names, and secrets before posting. Do not upload the full log, run history, or portable `Data` folder.

## Windows blocked a write, move, rename, or Recycle Bin action

Choose a regular local folder that you own. CtxDrop does not write output files,
move files, rename them, or send them to the Recycle Bin in the Windows,
Program Files (both architectures), or ProgramData folders. It refuses network,
device, alternate-stream, and substituted-drive paths for those operations.
Links, junctions, and online-only placeholders in the path also stop the action.
Choose the actual local folder instead of a link. Read-only checks, such as
SHA-256, do not need an output folder.

The CLI plan marks a known refusal as `blocked` without creating a folder or
probing writes. CtxDrop checks again before it writes. A check does not lock every
directory in the path: a concurrent change can still affect a run. This is a set
of checks against accidental changes, not a sandbox for external tools or
custom actions. It does not grant administrator access.
