# CtxDrop

[![CI](https://github.com/SeanShaffer88/CtxDrop/actions/workflows/ci.yml/badge.svg)](https://github.com/SeanShaffer88/CtxDrop/actions/workflows/ci.yml)
[![codecov](https://codecov.io/gh/SeanShaffer88/CtxDrop/graph/badge.svg)](https://codecov.io/gh/SeanShaffer88/CtxDrop)

Drop files on it, get a menu of quick actions for what you dropped: video to GIF, convert or compress images, extract audio, hash, zip, and so on.

Windows 10/11 x64 · installer or PortableApps portable · 10 languages · works with AI tools (MCP + CLI) · current version **0.20.2** ([changelog](CHANGELOG.md)) · [MIT License](LICENSE)

<a href="https://mcprush.com/to/ctxdrop-mcp?ref=badge"><img width="380" height="200" src="https://mcprush.com/badge/ctxdrop-mcp/card.svg" alt="CtxDrop MCP server" /></a>

**Having trouble?** See [Troubleshooting](docs/TROUBLESHOOTING.md) and
[Known Issues](docs/KNOWN_ISSUES.md) before opening an issue. Want to help?
See [CONTRIBUTING.md](CONTRIBUTING.md).

> **Platform support:** Windows 10/11 x64 today. The action catalog and platform
> services are OS-agnostic, so Linux and macOS are a matter of implementing one
> interface - see [ROADMAP.md](ROADMAP.md).

## What's new in 0.20.2

- **The Settings window opens at once**: the FFmpeg check no
  longer runs while the window opens. It runs after the window
  shows. Later opens reuse the result.
- **The Chains page shows its Create a chain button**: with no
  chain picked, the button stands in place of the blank editor.
- **Themed lists and text boxes have no white border**: the
  surface color marks the edge instead.

## What was new in 0.20.1

- **The Settings and Manage windows read right in the dark
  theme**: every control takes the theme colors now. No white
  lists. No faint section titles. The Appearance and Integrations
  sections show their controls again.
- **Settings is compact**: sections use titles and space, not
  boxes. A live preview sits beside the look controls. A size
  control sets the tile size. A missing log file says so.
- **Manage uses top tabs**: Chains, Watch folders, and Undo
  backups sit at the top. Chain steps carry numbers. No chain
  picked shows a Create a chain button.

## What was new in 0.20.0

- **The 147 actions are easier to trust and repeat**: watched
  folders no longer trigger themselves. A stopped run resumes with
  the exact files it started with. Resize, Shrink, and Trim can run
  one sample file first, so you see the result before the batch.
- **Chains are one-click recipes**: each chain gets a link in the
  Explorer Send To folder. A watch rule can run a chain and match
  files by type or name. A rule shows its files before you turn it on.
- **The picker opens short**: pinned and suggested actions come
  first. The search box has a label. A bottom line says what the
  marked action will do. Actions that change the original files
  show a review step first.
- **Setup has its own windows**: a Settings window holds the look,
  the links, the hotkey, and the logs. Chains, watches, and history
  share one Manage window. The tile menu keeps work only.
- **The tile has three designs**: Tile rests solid graphite and
  takes color only when a drop is ready. Edge Tab docks to a screen
  edge. Minimal rests as a small icon and opens on drag-over. The
  tile and the windows take separate themes. The accent can match
  Windows or use a custom color.

## What was new in 0.19.0

- **24 new actions, 147 in all**: shrink a video to a set size,
  split and merge audiobooks, convert ebooks and take their covers,
  edit audio tags, fade, silence and noise tools, split audio by
  length, silence or cue sheet, print files, make and copy
  playlists, open ISO files, check checksum files, make and open
  comic files, convert, shift, extract and embed subtitles, rename
  files, and read the text in a PDF.
- **The done notice gains an Open outputs button**: one file opens
  its folder with the file selected. The button has an Open With
  item and room for pinned programs.
- **Video join works again, and frames can take every frame**: the
  join reads its probe data from the right stream. Extract frames
  gains an Every frame mode and a JPG choice.

## What was new in 0.18.0

- **The watch takes many rules**: add one rule per folder. Each rule
  has its own folder, action, and preset. One rule can pause. The
  other rules keep watch.
- **Action chains run several actions as one job**: save a chain in
  the new Chains dialog. Drop files on a chain in the menu. Each step
  takes the files the step before it made. One undo restores the
  files you dropped.
- **A new action shrinks a picture to a set size**: pick the size
  limit in KB and the format. The action writes a copy under the
  limit. It lowers the quality first. It shrinks the picture next.

## What was new in 0.17.0

- **A global hotkey shows or hides the drop box**: press Ctrl+Alt+D
  in any app. Pick another chord in the drop box menu, or turn the
  hotkey off. The change works at once.
- **The app can watch a folder**: pick one folder and one action.
  New files run through the action on their own. Each run keeps its
  backup and its undo.
- **The done notice has an Undo button**: a run that saved a backup
  gets an Undo button. One click asks first. Undo puts the original
  files back.
- **The portable build uses shared build tools**: one build script
  and one preflight serve all projects. The build fetches the tools
  from DevTools at a pinned commit.

## What was new in 0.16.0

- **Favorites sit at the top of the menu**: right-click an action.
  Click Add to favorites. The action gets a row in the Favorites
  group at the top. Right-click again to remove it.
- **Recent actions sit under Favorites**: the menu shows the last
  five actions you ran. A run from the menu, the command line, or an
  AI tool all count. The newest run sits first.

## What was new in 0.15.0

- **Always on top is in the main menu**: the item sits at the top level
  of the drop box menu. The choice is saved. The change takes effect
  at once.
- **The drop box has four looks**: Classic, Rounded, Pill, and Ghost.
  Pick one in the Drop box style menu. The looks change the shape of
  the box, not just the color. Ghost rests at 70 % opacity. It turns
  solid when files drag over it or when it has the keyboard focus.
- **You can resize the drop box**: unlock the position first. Drag an
  edge or a corner. The box keeps its new size at the next start.

## What was new in 0.14.0

- **All screens use the chosen language**: the resume prompt and the
  preset row in the options window showed English text in every
  language. They now use the language you pick.
- **The drop target works from the keyboard**: click the drop target.
  Press Enter or the Menu key. The right-click menu opens.
- **Buttons take the Tab key**: the buttons in the menu window and the
  options window are in the Tab order. A focused button shows an
  accent border.
- **The Backups window names its controls**: Restore, Delete, and
  Close have key letters. The list and the report have names for
  screen readers.
- **Screen readers name the option fields**: each field in the options
  window carries its label as its spoken name.
- **The progress bar cannot jump back**: progress reports now stay
  in order.
- **A clearer command-line error**: `--set` or `--out-dir` with no
  value now names the option and what it needs.

## What was new in 0.13.0

- **Large batches**: the run shows progress for each file, with the name
  of the file in work. A stopped run is saved. At the next start, the app
  offers resume or discard.
- **Presets**: the options window can save, load, and delete named
  presets for an action. You can drag files onto an action row to run
  that action on those files.
- **Tray mode**: a tray mode can replace the floating drop target. Set
  it in the Window menu.
- **HEIC/AVIF photo details**: the app can carry HEIC and AVIF photo
  details into JPEG and TIFF results, read with ffprobe. The FFmpeg
  setup now installs `ffprobe.exe` with `ffmpeg.exe`.
- Everything from 0.12.0 is still here - see the [changelog](CHANGELOG.md).

## What was new in 0.12.0

- **Join video files**: drop two or more video files. The tool makes one
  MP4. The files can have mixed sizes and mixed formats. The first file
  sets the picture size. A file with no sound gets a silent track.
- Everything from 0.11.0 is still here - see the [changelog](CHANGELOG.md).

## What was new in 0.11.0

- **Normalize loudness for video**: the video tool uses the same loudness
  target as the audio tool.
- **Join audio files**: drop two or more audio files. The tool makes one
  MP3. The files can have mixed formats.
- **Add watermark**: the tool writes your text in the bottom-right corner
  of an image.
- **Extract pages**: the tool makes a new PDF from a page range. This tool
  needs Ghostscript.
- Everything from 0.10.0 is still here - see the [changelog](CHANGELOG.md).

## What was new in 0.10.0

- **Undo has a screen**: the menu has a **Backups** button. The button opens
  a list of all backup batches. Select a batch. Click **Restore** to undo
  the run. Click **Delete** to remove the batch.
- **AI tools can undo**: an AI tool can list the batches. The tool can undo
  one batch. The tool can delete one batch.
- **Media files get a full check**: the check decodes the full stream of a
  media file up to 256 MB. A damaged stream fails the check.
- Everything from 0.9.0 is still here - see the [changelog](CHANGELOG.md).

## What was new in 0.9.0

- **Progress always moves**: the bar moves during each run. The bar shows
  done only at the end. This works for all tools.
- **Cancel always works**: press Esc or click Cancel. The run stops. The
  run writes no files. Your original file stays safe.
- **Stronger tests**: tests now use corrupt files, very large files, and a
  missing tool. The tests check all default values. All built-in tools pass.
- Everything from 0.8.0 is still here - see the [changelog](CHANGELOG.md).

## What was new in 0.8.0

- **Undo for every run**: each run records a batch in a backup folder you
  control. `CtxDrop.exe undo` puts originals back and removes what the run
  made. `CtxDrop.exe backups` lists, restores or deletes batches.
- **Checks before and after**: a run first checks the files, the tool it
  needs and the free space, then proves every output before calling it done.
  A bad result is set aside in the batch's quarantine folder, never delivered.
- **More for the major types**: Change volume for audio, Change speed for
  video, Convert to AVIF for images, and Merge PDFs, PDF to images and
  Split PDF into pages (these three use Poppler, if you have it).
- Everything from 0.7.0 is still here - see the [changelog](CHANGELOG.md).

## Install

**Installer** (recommended): download `CtxDrop-v<version>-x64-Setup.exe` from [Releases](https://github.com/SeanShaffer88/CtxDrop/releases/latest) and run it. It installs for your account only (no admin), adds shortcuts and an uninstaller, asks which language you want (and sets CtxDrop to it), and offers to download FFmpeg when it isn't already on the PC. Silent install: `CtxDrop-v<version>-x64-Setup.exe --install --silent --lang de --optional all` (`--optional none` skips the FFmpeg download).

**Portable**:

1. Download `CtxDropPortable_<version>.paf.exe` from [Releases](https://github.com/SeanShaffer88/CtxDrop/releases/latest) and run it. Release notes list SHA-256 checksums.
2. Pick a folder; CtxDrop unpacks there as a PortableApps package. Run `CtxDropPortable.exe` in that folder.
3. Settings, the log and downloaded tools stay in the package's `Data` folder, so the whole package can move with you, and upgrading keeps them.
4. Run it once and right-click the drop target → **Add to Send To menu** and/or **Create desktop shortcut**.
5. Video/audio/WebP/HEIC need FFmpeg: CtxDrop offers a one-click download the first time you pick one of those actions (see [FFmpeg](#ffmpeg)).

Windows SmartScreen may warn about an unsigned download on first run: **More info → Run anyway**.

## Ways in

All of these feed the same pipeline (ingest → detect type → contextual menu → run):

| How | What happens |
|---|---|
| Drag files/folders onto `CtxDrop.exe` or a shortcut to it | The menu opens at the cursor |
| Right-click files → **Send To → CtxDrop** | Same (add it from the drop target's right-click menu) |
| Start `CtxDrop.exe` with no files | The floating **drop target** appears, or CtxDrop stays in the tray if you enabled tray mode |
| Click the drop target | File picker |

Only one CtxDrop process runs per user session. Later launches pass their files to it over a user-only named pipe, so all windows share one job queue and there's only ever one drop target.

### Floating drop target

- Drag it anywhere. Its position is saved to `config.json` and restored next time. A saved spot that's no longer on any monitor falls back to the bottom-right corner.
- Right-click it for **Lock position / Unlock position**, Choose files…, **Paste from clipboard**, Add to Send To, Create desktop shortcut, Open settings file, Language, **Theme**, **Window** (always on top, snap to screen edges, opacity, or **Use system tray instead**), AI tools, FFmpeg location, and **Exit**.
- Tray mode replaces the floating target. Right-click the tray icon for Choose files, Show drop target or Exit; double-click it to restore the target.
- **Paste from clipboard** (or Ctrl+V on the drop target) opens the menu for copied files; a copied image or text is first saved to Downloads as `Clipboard <date>.png`/`.txt`.
- **Themes**: Same as Windows, Light, Dark, AMOLED black, Neon, Industrial, High contrast.
- It snaps to screen edges and corners when dragged near them (hold Shift to place it freely).
- When locked, dragging doesn't move it (a padlock shows); drops, clicks and right-click still work.
- Files dragged over it highlight it ("Release"). Moving the window uses the mouse, not drag-and-drop, so it never triggers the drop highlight.
- Exit closes everything. A menu that's still converting asks before stopping.

### The menu

Sections per file type, the type with the most dropped files first, then Custom, then File actions. Keys: ↑↓ and Enter, number keys 1–9, typing filters, Esc closes (or clears the filter). Actions ending in `…` open an options dialog that remembers your last values; save common parameter sets as named presets. Drop files directly onto an action row to run that action on the new files. The last action you ran is offered first under **Recent**. Right-click an action to **Pin to top** or **Hide** it; right-click → **Show hidden actions** brings hidden ones back. Large batches show the active filename and completed-file count; Esc cancels. Afterwards: **O** opens the folder, **C** copies output paths.

Runs interrupted by a restart are saved locally. On the next launch, CtxDrop offers to resume or discard each saved run; resuming may repeat work completed just before the app closed.

<img src="docs/images/menu-documents.png" width="330" alt="The CtxDrop menu for two Word documents: convert to PDF, OpenDocument, RTF, plain text or HTML, Compare documents, then file actions such as hashes, checksums and compress to zip">

| Type | Actions |
|---|---|
| Video | GIF (preset / small / custom), MP4 H.264, compress for sharing, WebM, remux to MKV, extract MP3/WAV, remove audio, trim, resize (4K–360p), rotate, save a frame, extract frames |
| Image | Convert to PNG/JPG/WebP, resize 50% / fit 1920 / fit 1280 / custom, compress, strip metadata (lossless for JPG/PNG), rotate/flip, black and white, invert, trim borders, pad to square, thumbnail, .ico, to PDF (several images → one PDF), combine (side by side, stacked, contact sheet), compare two images (differences in red); animated GIF to MP4 |
| Audio | Convert to MP3/M4A/WAV/FLAC/OGG, normalize loudness (EBU R128), convert to mono, waveform image, trim |
| Document | Word/Excel/PowerPoint/OpenDocument/RTF to PDF; DOCX ⇄ ODT ⇄ RTF, to plain text or HTML; XLSX ⇄ ODS, to CSV; PPTX ⇄ ODP; HTML to PDF/DOCX; CSV to XLSX/ODS; compare two documents, spreadsheets, presentations or PDFs (needs [LibreOffice](#libreoffice)) |
| Archive | Extract .zip, .tar, .tar.gz/.tgz, .gz (blocks path-traversal entries; .zip checks free space first), copy a .zip's contents list |
| Text | Sort and clean lines (sort, dedupe, reverse, shuffle, trim, remove empty, number), change case (UPPER, lower, Title, Sentence, camelCase, PascalCase, snake_case, kebab-case), extract emails/links/IPs/numbers, strip HTML, word count, compare two files (side by side or unified diff); SRT ⇄ WebVTT, format/minify JSON, CSV ⇄ JSON, convert to UTF-8, LF/CRLF line endings, open in Notepad |
| Any | SHA-256 or another checksum (MD5, SHA-1, SHA-512, CRC-32) to clipboard, save a `.sha256` checksum file, size report, find duplicates, zip or .tar.gz, Base64/hex/URL encode and decode, program details for .exe/.dll (version, architecture, signature present, ASLR/DEP/CFG), copy path(s) / quoted paths / names, show in Explorer; drop two folders to compare them |

Type detection reads the file header (magic bytes) first and only falls back to the extension, so misnamed and extensionless files are classified correctly.

### Comparing two files or folders

Select exactly two files and the menu offers **Compare images…**, **Compare files…** (text) or **Compare documents…** (Word, Excel, PowerPoint, OpenDocument, RTF and PDF; needs [LibreOffice](#libreoffice)). Drop exactly two folders for **Compare folders…**. The result is saved beside the first one as `<first> vs <second>`, and a one-line summary is copied to the clipboard.

Images: the first image, the differing pixels in red with a box around them, and the second image. Small color changes up to the tolerance you choose are ignored.

![Two versions of a web page compared: the difference panel marks the changed text, the button whose color changed and the removed picture in red](docs/images/compare-images.png)

Text and documents: a side-by-side report with changed words highlighted (follows the system's light or dark mode), or a unified `.diff` if you prefer. Documents are compared by their text only:

- **Word, OpenDocument, RTF**: the text.
- **Spreadsheets**: every sheet, one line per row with the cell values as shown (formulas, formatting and charts aren't compared).
- **Presentations**: the text on each slide (not speaker notes).
- **PDFs**: the text on each page in reading order. Scanned pages are pictures of text and have none to compare.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/compare-text-dark.png">
  <img src="docs/images/compare-text-light.png" alt="Two drafts of a Word document compared side by side: changed lines in red and green with the changed words highlighted, and an added line">
</picture>

Folders: files only in one folder, files that changed, and how many are the same, with the changed lines of small text files (up to 100 of them) in expandable sections. Files of the same size are compared byte by byte; turn that off to compare by size and modified time only, which is much faster on big folders. Hidden and system files are skipped, as when dropping a folder.

## Output rules

- Written beside the source by default (`outputLocation`: `beside`, `subfolder`, or `folder`).
- Never overwrites anything: on a name collision it adds `_2`, `_3`, and so on.
- Work goes to a temp name (`name.ctxdrop-xxxxxx.partial.ext`) and is renamed only when it succeeds and isn't empty. Failed or canceled jobs leave nothing behind.
- If the source folder is read-only, output goes to `Documents\CtxDrop Output`.
- Stops early if the drive has less than 64 MB free. Extracting keeps 5% of the drive free (between 64 MB and 1 GB) and stops with a message rather than filling it.
- **Compress to .zip / .tar.gz**: a file another program has locked is left out and named in the result instead of failing the whole archive; files that are open but shared (a log being written) are still included.
- Leftovers from a crash or forced exit (decoded images in `%TEMP%\CtxDrop`, LibreOffice work folders, unfinished FFmpeg downloads) are removed at the next start once they're a day old.
- Image actions that write a JPG or TIFF keep the photo's date taken, camera and lens, exposure, author, copyright and caption. HEIC/AVIF metadata is read through FFprobe when available. They never copy GPS location, maker notes or serial numbers. The rotation is applied to the pixels so the photo stays upright. PNG, WebP, thumbnails and combined images carry none of it, and **Strip metadata** removes everything.
- Online-only cloud files (OneDrive and similar) aren't downloaded just to show the menu; their type is judged from the name.

## FFmpeg

Video, audio, WebP, HEIC and AVIF work needs FFmpeg, which isn't bundled (it's large and GPL-licensed). Those actions still appear without it, marked "needs FFmpeg". Picking one (or right-clicking the drop target → **FFmpeg not found — set up…**) offers:

- **Download FFmpeg (~114 MB)**: fetches the pinned [FFmpeg 9.1 essentials build](https://github.com/GyanD/codexffmpeg/releases/tag/9.1) from Gyan's GitHub releases over HTTPS, refuses it unless the SHA-256 and size match the values built into CtxDrop, checks that it runs, and keeps `ffmpeg.exe`, `ffprobe.exe` and the license in `%LocalAppData%\CtxDrop\tools`. Nothing is downloaded unless you click it. To remove it, delete that folder.
- **Locate ffmpeg.exe…**: use a copy you already have.
- **Copy winget command**: `winget install --id Gyan.FFmpeg -e`.

CtxDrop looks in the configured path, next to the exe, `%LocalAppData%\CtxDrop\tools`, then PATH, WinGet, Chocolatey and Scoop. PNG, JPG, GIF, BMP, TIFF and ICO are handled by Windows' built-in GDI+.

## LibreOffice

Document conversions run the free [LibreOffice](https://www.libreoffice.org) office suite in the background (headless, with a throwaway profile, so it works even while you have LibreOffice open). It isn't bundled and CtxDrop never downloads it (~350 MB): install it yourself, for example `winget install TheDocumentFoundation.LibreOffice`. Until then the document actions are marked "needs LibreOffice" and picking one explains where to get it. CtxDrop looks in `officePath`, `Program Files\LibreOffice`, Scoop and PATH. Images to PDF and all text/data conversions are built in and need nothing. A conversion may take 5 minutes plus 2 per 10 MB of input (at most an hour) before it's stopped as stuck.

## Languages

English, Español, Français, Deutsch, Italiano, Português (Brasil), Русский, 日本語, 한국어 and 简体中文. CtxDrop follows the Windows display language by default; change it from the drop target's right-click menu → **Language**, with `CtxDrop.exe language <code>`, or with `"language"` in the settings file (`auto` = follow Windows). Command-line and MCP output stays English so scripts and AI tools can rely on it.

## AI tools (Claude, Codex, ChatGPT and others)

CtxDrop works from AI assistants as well as by hand:

- **MCP server**: `CtxDrop.exe mcp` (stdio). Claude Code: `claude mcp add ctxdrop -- "C:\path\to\CtxDrop.exe" mcp`. The drop target's right-click menu → **AI tools** copies ready-made setup for Claude Code, Claude Desktop/Cursor/VS Code (JSON) and Codex (TOML), with the right path filled in.
- **CLI with JSON output** for any agent that can run commands (Codex, ChatGPT with a shell, scripts): `CtxDrop.exe actions --json`, `CtxDrop.exe run video.gif clip.mp4 --set fps=12 --json`, `CtxDrop.exe detect --json`, `CtxDrop.exe ffmpeg status --json`, `CtxDrop.exe libreoffice --json`. Stable exit codes: 0 ok, 1 failed, 2 usage, 3 FFmpeg needed, 4 LibreOffice needed.
- `CtxDrop.exe guide` prints the full agent guide; it's also at [docs/AI.md](docs/AI.md).

Outputs never overwrite existing files, and the same action ids, parameters and error codes are used by the menu, the CLI and MCP.

## Settings

`%AppData%\CtxDrop\config.json` (comments and trailing commas allowed). If you put a file named `CtxDrop.portable` next to the exe, everything is kept beside the exe instead. A config file with errors is never overwritten; CtxDrop uses defaults and says so in the menu. While it has errors (or can't be written), a setting you change still applies but isn't remembered: the drop target says so once and offers to open the file, the menu shows it as a warning, and `CtxDrop.exe language` fails with `settings_not_saved` (exit 1).

```jsonc
{
  "outputLocation": "beside",        // beside | subfolder | folder
  "subfolderName": "CtxDrop",
  "outputFolder": null,              // used when outputLocation is "folder"
  "language": "auto",                // auto | en es fr de it pt-BR ru ja ko zh-Hans
  "closeOnFocusLoss": true,
  "closeWhenDone": false,
  "ffmpegPath": null,
  "officePath": null,                // soffice.com, or LibreOffice's program folder
  "disabledPacks": [],               // packs to hide: media, image, docs, text, archives, core (all on by default)
  "lowMemoryMode": false,            // true: one job at a time, lower input limits
  "dependencyPaths": {},             // optional tools by id, e.g. { "pandoc": "C:\\tools\\pandoc.exe" }
  "maxParallelJobs": 2,
  "jpegQuality": 90,
  "maxFolderFiles": 2000,
  "theme": "system",                 // system light dark amoled neon industrial contrast
  "dropTarget": { "x": 1700, "y": 900, "locked": false, "alwaysOnTop": true, "useSystemTray": false, "opacity": 100, "snapToEdges": true },
  "pinnedActions": [],               // action ids shown first, e.g. ["image.compress"]
  "hiddenActions": [],               // action ids left out of the menu
  "customActions": [
    {
      "title": "Optimize PNG (oxipng)",
      "appliesTo": [".png"],          // kinds: video image audio document archive text any; or extensions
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
- Text actions (encoding, line endings, sort, case, extract, JSON/CSV, subtitles, word count, encode/decode) take files up to 64 MB; larger files are refused with a message instead of running out of memory.
- Compare folders: up to 200,000 files per folder. A drop stops after `maxFolderFiles` files (2,000 by default); if the first folder alone fills that, the second isn't seen and Compare folders isn't offered. Raise `maxFolderFiles` in the settings for very large folders.
- Comparisons: the `.diff` output is for reading. Line endings are normalized and there's no "no newline at end of file" marker, so `patch`/`git apply` may not apply it exactly.
- Images: up to 100 megapixels (e.g. 12,000 × 8,000), for both the image dropped and the image made; larger ones are refused with a message.
- Comparisons: text up to 64 MB and 2 million lines. When two texts differ in more than 4,000 lines, everything between their common start and end is shown as replaced, so the +/− counts are higher than the true minimum.

## Build

```powershell
dotnet test CtxDrop.slnx
./tools/publish.ps1      # dist/CtxDrop.exe (self-contained, ~50 MB) and dist/CtxDrop-lite.exe (~0.4 MB, needs .NET 10 Desktop Runtime)
./tools/package.ps1      # release archives (.zip, .7z; needs 7-Zip) and the installer (needs CrimsonInstall, below)
./tools/make-icon.ps1    # regenerates the app icon
```

Requires the .NET 10 SDK (pinned in `global.json`). Version and metadata live in `Directory.Build.props`.

The installer is packed with [CrimsonInstall](https://github.com/SeanShaffer88/CrimsonInstall) (v0.10.0+) from `installer/installer.toml`. `package.ps1` uses `-CrimsonInstall <exe>`, `%CRIMSONINSTALL_EXE%`, or a sibling `..\CrimsonInstall` build, and skips the installer with a warning when none is found. A local CrimsonInstall build made without `windres` has no resource section, so add `-NoStamp` (the installer then keeps the stub's icon and version info).

Translations are `src/CtxDrop/Localization/<code>.json`; English lives inline in the code as the fallback. The tests fail if a language misses a key or a `{0}` placeholder.

## Releasing

1. Move the `[Unreleased]` notes in `CHANGELOG.md` under a new `## [x.y.z] - date` heading, and bump `<Version>` in `Directory.Build.props`.
2. Commit, then tag and push:

   ```powershell
   git tag v0.2.0
   git push origin main v0.2.0
   ```

3. `.github/workflows/release.yml` runs the tests, builds the self-contained exe with that version, checks that both archives contain exactly `CtxDrop.exe` (byte-identical), builds CrimsonInstall at the ref pinned in the workflow (`CRIMSONINSTALL_REF`), packs and verifies the installer, and publishes a GitHub release with the installer, the `.zip`, the `.7z` and that version's changelog section plus SHA-256 checksums. A tag with a suffix (`v0.2.0-beta.1`) becomes a pre-release.

You can also run it from the Actions tab (**Release → Run workflow**) with a version; that creates the tag at the chosen commit.

Layout: `Core/` (ingest, detection, actions, jobs, FFmpeg, image ops; no UI), `Platform/` (Win32, single instance, shell), `UI/` (menu, drop target, options dialog, theme). The log is at `%LocalAppData%\CtxDrop\ctxdrop.log`.

What's planned next is in [ROADMAP.md](ROADMAP.md).

## License

[MIT](LICENSE) © 2026 Sean Shaffer. FFmpeg is not included; it is a separate program under its own license (GPL for the build CtxDrop can download), fetched only when you ask.
