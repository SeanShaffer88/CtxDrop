# CtxDrop

Drop files on it, get a menu of quick actions for what you dropped: video to GIF, convert or compress images, extract audio, hash, zip, and so on.

Windows 10/11 x64 · single portable `.exe` · no installer · current version **0.1.0** ([changelog](CHANGELOG.md)) · [MIT License](LICENSE)

## Install

1. Download `CtxDrop-<version>-win-x64.zip` or `.7z` from [Releases](https://github.com/SeanShaffer88/CtxDrop/releases/latest). Both hold the same single `CtxDrop.exe`. Release notes list SHA-256 checksums.
2. Put `CtxDrop.exe` anywhere, for example `%LocalAppData%\Programs\CtxDrop\`.
3. Run it once and right-click the drop target → **Add to Send To menu** and/or **Create desktop shortcut**.
4. Optional, for video/audio/WebP/HEIC: `winget install Gyan.FFmpeg`.

Windows SmartScreen may warn about an unsigned download on first run: **More info → Run anyway**.

## Ways in

All of these feed the same pipeline (ingest → detect type → contextual menu → run):

| How | What happens |
|---|---|
| Drag files/folders onto `CtxDrop.exe` or a shortcut to it | The menu opens at the cursor |
| Right-click files → **Send To → CtxDrop** | Same (add it from the drop target's right-click menu) |
| Start `CtxDrop.exe` with no files | A small always-on-top **drop target** appears; drop files on it |
| Click the drop target | File picker |

Only one CtxDrop process runs per user session. Later launches pass their files to it over a user-only named pipe, so all windows share one job queue and there's only ever one drop target.

### Floating drop target

- Drag it anywhere. Its position is saved to `config.json` and restored next time. A saved spot that's no longer on any monitor falls back to the bottom-right corner.
- Right-click it for **Lock position / Unlock position**, Choose files…, Add to Send To, Create desktop shortcut, Open settings file, FFmpeg location, and **Exit**.
- When locked, dragging doesn't move it (a padlock shows); drops, clicks and right-click still work.
- Files dragged over it highlight it ("Release"). Moving the window uses the mouse, not drag-and-drop, so it never triggers the drop highlight.
- Exit closes everything. A menu that's still converting asks before stopping.

### The menu

Sections per file type, the type with the most dropped files first, then Custom, then File actions. Keys: ↑↓ and Enter, number keys 1–9, typing filters, Esc closes (or clears the filter). Actions ending in `…` open a small options dialog that remembers your last values. During a job you get per-file progress and Esc cancels. Afterwards: **O** opens the folder, **C** copies output paths.

| Type | Actions |
|---|---|
| Video | GIF (preset / small / custom), MP4 H.264, compress for sharing, WebM, remux to MKV, extract MP3/WAV, remove audio, trim, save a frame, extract frames |
| Image | Convert to PNG/JPG/WebP, resize 50% / fit 1920 / fit 1280 / custom, compress, strip metadata (lossless for JPG/PNG), rotate/flip, thumbnail, .ico; animated GIF to MP4 |
| Audio | Convert to MP3/M4A/WAV/FLAC/OGG, normalize loudness (EBU R128), trim |
| Archive | Extract .zip (blocks path-traversal entries, checks free space first) |
| Text | Open in Notepad |
| Any | SHA-256 to clipboard, zip, copy path(s), show in Explorer |

Type detection reads the file header (magic bytes) first and only falls back to the extension, so misnamed and extensionless files are classified correctly.

## Output rules

- Written beside the source by default (`outputLocation`: `beside`, `subfolder`, or `folder`).
- Never overwrites anything: on a name collision it adds `_2`, `_3`, and so on.
- Work goes to a temp name (`name.ctxdrop-xxxxxx.partial.ext`) and is renamed only when it succeeds and isn't empty. Failed or canceled jobs leave nothing behind.
- If the source folder is read-only, output goes to `Documents\CtxDrop Output`.
- Stops early if the drive has less than 64 MB free.

## FFmpeg

Video, audio, WebP, HEIC and AVIF work needs FFmpeg, which isn't bundled (about 100 MB, and the full builds are GPL). Install it with `winget install Gyan.FFmpeg`, or use **Locate…**. CtxDrop looks in the configured path, next to the exe, `%LocalAppData%\CtxDrop\tools`, then PATH, WinGet, Chocolatey and Scoop. Without FFmpeg those actions still appear, marked "needs FFmpeg", and selecting one explains how to get it. PNG, JPG, GIF, BMP, TIFF and ICO are handled by Windows' built-in GDI+.

## Settings

`%AppData%\CtxDrop\config.json` (comments and trailing commas allowed). If you put a file named `CtxDrop.portable` next to the exe, everything is kept beside the exe instead. A config file with errors is never overwritten; CtxDrop uses defaults and says so in the menu.

```jsonc
{
  "outputLocation": "beside",        // beside | subfolder | folder
  "subfolderName": "CtxDrop",
  "outputFolder": null,              // used when outputLocation is "folder"
  "closeOnFocusLoss": true,
  "closeWhenDone": false,
  "ffmpegPath": null,
  "maxParallelJobs": 2,
  "jpegQuality": 90,
  "maxFolderFiles": 2000,
  "dropTarget": { "x": 1700, "y": 900, "locked": false },
  "customActions": [
    {
      "title": "Optimize PNG (oxipng)",
      "appliesTo": [".png"],          // kinds: video image audio archive text any; or extensions
      "exe": "C:\\tools\\oxipng.exe", // absolute path, or a name found on PATH (never the current folder)
      "args": ["-o", "4", "--out", "{output}", "{input}"],
      "outputExt": null,              // null = same as input, "" = no output file
      "outputSuffix": "_opt"
    }
  ]
}
```

Custom commands get an argv array (`{input} {output} {inputDir} {name} {stem} {ext}`). No shell is involved, so a filename can't inject commands. `{output}` is the temp path; CtxDrop renames it after the command exits successfully.

## Limits

- Explorer passes dropped files on one command line, capped at 32,767 characters. With hundreds of long paths, Windows refuses to launch. Drop the folder instead, or use the floating target, which has no such limit.
- If CtxDrop runs as administrator, Windows blocks drops from Explorer. The drop target shows a warning; use Choose files…
- HEIC/AVIF decoding depends on your FFmpeg build.

## Build

```powershell
dotnet test CtxDrop.slnx
./tools/publish.ps1      # dist/CtxDrop.exe (self-contained, ~50 MB) and dist/CtxDrop-lite.exe (~0.4 MB, needs .NET 10 Desktop Runtime)
./tools/package.ps1      # release archives: dist/CtxDrop-<version>-win-x64.zip and .7z (needs 7-Zip)
./tools/make-icon.ps1    # regenerates the app icon
```

Requires the .NET 10 SDK (pinned in `global.json`). Version and metadata live in `Directory.Build.props`.

## Releasing

1. Move the `[Unreleased]` notes in `CHANGELOG.md` under a new `## [x.y.z] - date` heading, and bump `<Version>` in `Directory.Build.props`.
2. Commit, then tag and push:

   ```powershell
   git tag v0.2.0
   git push origin main v0.2.0
   ```

3. `.github/workflows/release.yml` runs the tests, builds the self-contained exe with that version, checks that both archives contain exactly `CtxDrop.exe` (byte-identical), and publishes a GitHub release with the `.zip`, the `.7z` and that version's changelog section plus SHA-256 checksums. A tag with a suffix (`v0.2.0-beta.1`) becomes a pre-release.

You can also run it from the Actions tab (**Release → Run workflow**) with a version; that creates the tag at the chosen commit.

Layout: `Core/` (ingest, detection, actions, jobs, FFmpeg, image ops; no UI), `Platform/` (Win32, single instance, shell), `UI/` (menu, drop target, options dialog, theme). The log is at `%LocalAppData%\CtxDrop\ctxdrop.log`.

## License

[MIT](LICENSE) © 2026 Sean Shaffer. FFmpeg is not included; it is a separate program under its own license.
