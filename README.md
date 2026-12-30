<div align="center">

# CtxDrop

<img src="docs/images/ctxdrop-banner.png" alt="CtxDrop Drop Gate logo: Drop a file. Get work done. Contextual File Actions for Windows." width="760">

**Drop a file. Pick an action. Get work done.**

Convert images, work with PDFs, process media, organize files, and extract cited context on Windows 11 x64.

**Documentation:** **English** · [Español](docs/i18n/README.es.md) · [Français](docs/i18n/README.fr.md) · [Deutsch](docs/i18n/README.de.md) · [Italiano](docs/i18n/README.it.md) · [Português (Brasil)](docs/i18n/README.pt-BR.md) · [Polski](docs/i18n/README.pl.md) · [日本語](docs/i18n/README.ja.md) · [简体中文](docs/i18n/README.zh-Hans.md)

[Download](#start-here) · [Quick start](#quick-start) · [Screenshots](#screenshots) · [Guide](#help-and-reference) · [Changelog](CHANGELOG.md)

[![Latest stable release](https://img.shields.io/github/v/release/SeanShaffer88/CtxDrop?label=Stable)](https://github.com/SeanShaffer88/CtxDrop/releases/latest)
[![CI on main](https://github.com/SeanShaffer88/CtxDrop/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/SeanShaffer88/CtxDrop/actions/workflows/ci.yml?query=branch%3Amain)
[![Windows 11 x64](https://img.shields.io/badge/Windows-11%20x64-0078d4)](docs/KNOWN_ISSUES.md)
[![MIT license](https://img.shields.io/badge/license-MIT-green)](LICENSE)

</div>

## Start here

**[Latest stable release](https://github.com/SeanShaffer88/CtxDrop/releases/latest) · [All releases](https://github.com/SeanShaffer88/CtxDrop/releases)**

The verified release below is [1.12.0](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v1.12.0). Use the latest stable release for everyday work and avoid installing a test package over work you depend on.

| Choose a package | Download 1.12.0 | What you get |
| --- | --- | --- |
| Windows installer (.msi) | [Download MSI](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.12.0/CtxDrop-v1.12.0-x64-Setup.msi) | Per-user installation with Start/desktop shortcuts |
| PortableApps (.paf.exe) | [Download PortableApps](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.12.0/CtxDropPortable_1.12.0.paf.exe) | PortableApps package with settings and tools retained in Data |
| Standalone ZIP (.zip) | [Download ZIP](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.12.0/CtxDrop-1.12.0-win-x64.zip) | Extract and run; includes CLI and the .NET runtime |
| File integrity | [SHA256SUMS](https://github.com/SeanShaffer88/CtxDrop/releases/download/v1.12.0/SHA256SUMS) | Compare the downloaded file with its published SHA-256 |

**Download safely:** use the official GitHub release page and compare the downloaded file's SHA-256 with the published checksum. On Windows, SmartScreen may warn about an unfamiliar application. Do not bypass warnings automatically: if the source or file cannot be verified, stop. A matching hash checks file integrity; it does not independently authenticate the publisher. See [Troubleshooting](docs/TROUBLESHOOTING.md#windows-protected-your-pc-smartscreen).

**If you use stable 0.22.1:** Do not use Undo or Restore after a rename in that version. Use File Explorer to rename the file back. If the old name is in use, keep both files. See the [0.22.1 release warning](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1#before-you-use-undo-on-a-rename).

Version 1.12.0 passed native Windows 11 clean installation, reinstall, upgrade and removal checks, PortableApps update and relocation checks, and the fixed-drive inspection workflow. All six published files were hash-verified. The [selected-file ZIP browser](docs/ZIP-SELECTION.md), introduced in 1.11.0, remains a desktop-only interactive action with bounded ordinary ZIP support; it is not available through CLI, MCP, watches or chains. Physical mixed-DPI transitions and Narrator speech remain separate qualification checks. See the [quality checklist](docs/QUALITY-GAP-CHECKLIST.md), [known issues](docs/KNOWN_ISSUES.md) and [release notes](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v1.12.0).

**Language support:** English is the supported app language. Nine other UI translations remain available as community previews; native-speaker review of warnings and recovery prompts is pending. The localized quick guides linked above are machine-translated new-user overviews awaiting review; the detailed manual below remains canonical English. They are not a claim that every linked language is supported by the app (Polish is documentation only).

## Quick start

1. [Choose the installer or portable package](#start-here) for Windows 11 x64.
2. Open CtxDrop and drop a file onto its floating box.
3. Choose a relevant action and check where it will save the result. Video and audio actions need [FFmpeg](#ffmpeg); some document actions need [LibreOffice](#libreoffice).

![CtxDrop cascading actions and file toolbar for a dropped PDF](docs/images/menu-context-pdf.jpg)

*CtxDrop shows actions for the file you dropped instead of a fixed list of tools.*

## Install

**Standard installer (1.0 or later):** open `CtxDrop-v<version>-x64-Setup.msi`. It installs CtxDrop for your account. It adds Start and desktop shortcuts. Open **CtxDrop (Installed)** from Start after the installer closes. The installer does not download tools. CtxDrop offers to set up FFmpeg when you use an action that needs it.

### Move from the older EXE installer

<details>
<summary>Detailed migration steps</summary>

1. Back up your projects and settings. Check the old install folder for files that you added. Copy those files to a different folder.
2. If you have 0.22.0, install [0.22.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.22.1) over it first. If you have 0.23.0-beta.1, install [0.23.0-beta.3](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.23.0-beta.3) over it first. The older uninstallers can remove files that you added.
3. Close CtxDrop. In **Settings > Apps > Installed apps**, uninstall the old CtxDrop. Choose **No** when the old uninstaller asks to remove your data.
4. Open the MSI. It uses a different program folder and reads the same settings. If the old folder still has files, keep it until you check your backup. Do not remove it as part of this procedure.

</details>

<details>
<summary>Install or remove the MSI without prompts</summary>

Run `msiexec /i "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart` to install. Run `msiexec /x "CtxDrop-v<version>-x64-Setup.msi" /qn /norestart` to remove it. The MSI keeps your data when it removes CtxDrop. Close CtxDrop before you update or remove it.

</details>


**PortableApps package**:

1. Download `CtxDropPortable_<version>.paf.exe` and `SHA256SUMS` from the [official release](https://github.com/SeanShaffer88/CtxDrop/releases/latest). Verify the SHA-256 before running the file.
2. Choose a folder. CtxDrop extracts a PortableApps package into that folder. Run `CtxDropPortable.exe` in that folder.
3. The settings, the log and the downloaded tools stay in the `Data` folder of the package. Thus you can move the full package, and an upgrade keeps these files.
4. Run CtxDrop one time. Right-click the drop target, then select **Add to Send To menu**, **Create desktop shortcut**, or both.
5. Video, audio, WebP and HEIC actions need FFmpeg. The first time that you choose one of these actions, CtxDrop offers a one-click download. Refer to [FFmpeg](#ffmpeg).

See the [download safety guidance](#start-here) if Windows SmartScreen shows a warning.

**Standalone Windows archive**: extract `CtxDrop-<version>-win-x64.zip` and run `CtxDrop.exe`. The archive includes the CLI, required .NET runtime, notices, and a portable-state marker. Configuration and owned operation scratch stay within the documented portable boundary. External tools and native runtimes can maintain their own caches. Remove the marker before first launch to use normal per-user state instead.

The separate `CtxDrop-BackgroundRemoval-<version>-win-x64.zip` archive is optional. Extract it into its own folder and configure its executable path; keep its dependencies separate from the main application's files. The Windows archive includes the standard .NET runtime. The original managed evaluator supports the documented U2netp model profile and needs separately configured FFmpeg and a local model with its expected SHA-256. It ships no model, native ONNX Runtime or VC140 redistributable DLLs. See [optional engines](docs/OPTIONAL-ENGINES.md). Linux and macOS releases are not produced.

## Screenshots

The main action-menu preview is shown above in [Quick start](#quick-start).

<details>
<summary>More screenshots</summary>

![CtxDrop cascading actions and file toolbar for a dropped PNG](docs/images/menu-context-png.jpg)

![CtxDrop: compare images](docs/images/compare-images.png)

![CtxDrop: compare text dark](docs/images/compare-text-dark.png)

![CtxDrop: compare text light](docs/images/compare-text-light.png)

</details>

## Help and reference

<details>
<summary>How to use CtxDrop, and how to solve problems</summary>

Drop files on CtxDrop. It shows a menu of quick actions for those files: make a GIF from a video, convert or compress images, extract audio, make a hash, make a zip file, and more.

Windows 11 x64 only. See [Known Issues](docs/KNOWN_ISSUES.md) for the current support limits. [Command line and MCP](docs/AI.md) · [Changelog](CHANGELOG.md) · [MIT License](LICENSE).

<a href="https://mcprush.com/seanshaffer88/ctxdrop-mcp"><img width="380" height="200" src="https://mcprush.com/badge/ctxdrop-mcp/card.svg" alt="CtxDrop MCP server" /></a>

For the current MCP bundle, use [GitHub Releases](https://github.com/SeanShaffer88/CtxDrop/releases/latest).

**Do you have a problem?** Read [Troubleshooting](docs/TROUBLESHOOTING.md) and
[Known Issues](docs/KNOWN_ISSUES.md) before you open an issue. To help with the
project, read [CONTRIBUTING.md](CONTRIBUTING.md).

[What were you trying to do?](https://github.com/SeanShaffer88/CtxDrop/issues/new?template=feature_request.yml) Tell us what you dropped, what result you needed, and which step got in the way. You do not need to send us your files.

> **Platform support:** Windows 11 x64 only. The native Windows host is the released interface. Shared runtime and experimental portable-host source remain available for development; their presence does not establish another supported release platform. Screen-reader use, physical display transitions and installer lifecycle retain separately documented qualification limits.

## Features

Use CtxDrop for text, images, PDF files, barcodes, and media. Make context bundles with citations. Search the bundles on your computer. Optional local engines provide speech/subtitles, alternate OCR/layout, upscaling, background removal, grammar reports and stem separation. Menus keep action variants in submenus, inspect file-type evidence, and separate universal utilities. Appearance follows Windows theme/accent by default, with saved overrides. See [context bundles](docs/CONTEXT-BUNDLES.md), [utility behavior](docs/IMAGE-PDF-MEDIA.md), and [optional engines](docs/OPTIONAL-ENGINES.md).
The [changelog](CHANGELOG.md) lists all changes in each release. The [roadmap](ROADMAP.md) shows the plans.

## How to start CtxDrop

All of these methods send the files through the same steps: read the paths, find the file types, show the menu, run the action.

| How | What occurs |
|---|---|
| Drag files or folders onto `CtxDrop.exe` or onto a shortcut to it | The menu opens at the cursor |
| Right-click files → **Send To → CtxDrop** | The same (add this item from the right-click menu of the drop target) |
| Start `CtxDrop.exe` with no files | The floating **drop target** opens. If you set tray mode, CtxDrop stays in the tray |
| Click the drop target | A file picker opens |

Only one CtxDrop process runs in each user session. When you start CtxDrop again, the new start sends its files to the running process through a named pipe that only your user can use. Thus all windows use one job queue, and there is always only one drop target.

### Floating drop target

- You can drag it to any position. CtxDrop saves the position in `config.json` and uses it the next time. If the saved position is not on a monitor now, the drop target goes to the bottom-right corner.
- Right-click it for **Always on top**, **Lock position / Unlock position**, Choose files…, **Paste from clipboard**, Add to Send To, Create desktop shortcut, Open settings file, Language, **Theme**, **Window** (snap to screen edges, opacity, or **Use system tray instead**), AI tools, FFmpeg location, and **Exit**.
- The optional tray icon stays available when the Drop-Box is visible and when it is hidden. Right-click the tray icon for Choose files, Paste, Manage, Settings, Always on top, Recent runs, Reset position, Pause/Resume watches, Show/Hide Drop-Box, and Quit. Double-click it to show the drop target again.
- **Paste from clipboard** (or Ctrl+V on the drop target) opens the menu for copied files. Pasted images still save to Downloads as `Clipboard <date>.png`.
- **Drop or paste text or a link** to copy it, trim it, or format a web link as Markdown. CtxDrop can remove recognized tracking fields from some links. It does not open the link or save the text unless you choose **Save text for file actions**. It does not record clipboard history.
- **Themes**: New profiles use **Glass (Windows)**, following Windows light/dark colors and accent. Existing saved themes and custom accents stay as saved. In **Settings → Appearance**, choose Glass for the tile or popup, then adjust **Background Opacity** (40–95%, default 80%). This controls the tint over Windows glass; text and controls stay opaque. **Tile Opacity** is the separate saved setting used by other tile themes. Glass keeps text and controls opaque while adjusting only the background tint. Windows transparency off, high contrast, unsupported systems or a native failure use a solid background. Native glass requires Windows 11 build 22621 or later. **Same as Windows** and all six named designs remain available. New profiles show only an icon on the Drop-Box; turn on **Show label** to display **Drop**.
- When you drag the drop target near a screen edge or corner, it moves to that edge or corner. To put it in a different position, hold Shift.
- When the drop target is locked, you cannot drag it (a padlock shows). Drops, clicks and right-clicks continue to operate.
- Hold **Ctrl** and use the wheel over the tile to resize it. CtxDrop preserves its proportions, clamps it to the working area, and remembers logical dimensions. Locking also prevents resizing; Edge and Minimal styles keep their own sizes.
- When you drag files over the drop target, it changes color. If **Show label** is on, the text changes to **Release**. To move the window, CtxDrop uses the mouse and not drag-and-drop, so a move never shows this color.
- Exit closes all windows. If a menu is converting files, CtxDrop asks before it stops.

### The menu

Press **F1** when the Drop-Box or the action picker has focus to see keyboard shortcuts. You can also open **Keyboard shortcuts** from the Drop-Box context menu.

The menu shows applicable categories for the inspected file type. Convert, Resize, Rotate and other variants open cascading submenus. Mixed drops retain typed branches and exact eligible file counts. Universal utilities stay in the bottom File branch; file-management shortcuts use the separate icon toolbar.

- Keys: arrows navigate categories and submenus; Enter selects an action. Type to filter while preserving category paths. Escape closes the current submenu before the menu.
- An action that ends with `…` opens an options dialog. The dialog keeps your last values. You can save sets of values that you use frequently as named presets.
- To run an action on new files, drop the files directly on the row of that action.
- Pins and recent usage never promote variants into a flat top-level list. Hidden actions can be restored through management.
- The icon toolbar offers Copy files, Move, Rename, Properties and Delete. Tooltips and accessible names identify each icon. Move preflights destinations; Delete uses the platform trash with confirmation and has no permanent-delete fallback. These operations act on the current displayed file snapshot.
- For a large batch, the menu shows the file that CtxDrop works on and the number of completed files. To cancel, push Esc.
- After the run: push **O** to open the folder, or **C** to copy the output paths.
- In Settings, press **Ctrl+F** to search the labels and section names. Use the arrows to select a result, **Enter** to go to it, or **Esc** to clear the search. Search does not change a setting.

If a restart stops a run, CtxDrop saves the run on the computer. The next time that CtxDrop starts, it asks if you want to continue or delete each saved run. When a run continues, CtxDrop can do again some work that it completed just before the app closed.

<img src="docs/images/menu-context-pdf.jpg" width="330" alt="PDF action categories in cascading menus, with universal file utilities separated at the bottom">

| Type | Actions |
|---|---|
| Video | GIF (preset / small / custom), MP4 H.264, compress for sharing, WebM, remux to MKV, extract MP3/WAV, remove audio, trim, resize (4K–360p), rotate, save a frame, extract frames |
| Image | Convert to PNG/JPG/WebP, resize 50% / fit 1920 / fit 1280 / custom, compress, strip metadata (lossless for JPG/PNG), rotate/flip, black and white, invert, trim borders, pad to square, thumbnail, .ico, to PDF (more images → one PDF), combine (side by side, stacked, contact sheet), compare two images (differences in red); animated GIF to MP4 |
| Audio | Convert to MP3/M4A/WAV/FLAC/OGG, normalize loudness (EBU R128), convert to mono, waveform image, trim |
| Document | Word/Excel/PowerPoint/OpenDocument/RTF to PDF; DOCX ⇄ ODT ⇄ RTF, to plain text or HTML; XLSX ⇄ ODS, to CSV; PPTX ⇄ ODP; HTML to PDF/DOCX; CSV to XLSX/ODS; compare two documents, spreadsheets, presentations or PDFs (needs [LibreOffice](#libreoffice)) |
| Archive | Browse and select files from a bounded ordinary ZIP (desktop only); extract .zip, .tar, .tar.gz/.tgz, .gz (CtxDrop blocks entries that try to write outside the folder; for .zip, it first makes sure that there is sufficient free space), copy the list of contents of a .zip |
| Text | Sort and clean lines (sort, remove duplicates, reverse, shuffle, trim, remove empty lines, number), change case (UPPER, lower, Title, Sentence, camelCase, PascalCase, snake_case, kebab-case), extract emails/links/IPs/numbers, strip HTML, count words, compare two files (side by side or unified diff); SRT ⇄ WebVTT, format/minify JSON, CSV ⇄ JSON, convert to UTF-8, LF/CRLF line endings, open in Notepad |
| Any | SHA-256 or a different checksum (MD5, SHA-1, SHA-512, CRC-32) to the clipboard, save a `.sha256` checksum file, size report, find duplicates, zip or .tar.gz, Base64/hex/URL encode and decode, program details for .exe/.dll (version, architecture, signature present, ASLR/DEP/CFG), copy path(s) / quoted paths / names, show in Explorer; drop two folders to compare them |

To find the file type, CtxDrop first reads the file header (magic bytes). It uses the extension only when the header does not tell the type. Thus CtxDrop finds the correct type for files that have an incorrect extension or no extension.

### Compare two files or folders

**Preparing an upload?** Search for **upload limit** or a phrase such as **under 500 KB** to find the image or video size action. Search does not start the action or set the limit. The size controls use KiB or MiB. If a site means 500,000 bytes by “500 KB,” set the image limit to 488 KiB (499,712 bytes). Check the saved size in the result.

**After a batch:** Use **Retry failed files** when it is available. It does not run the files that succeeded. For a small set of completed local files, drag from **Open outputs** to another app, or choose **Copy completed files** in the arrow menu. CtxDrop offers a copy, not a move.

When you select exactly two files, the menu shows **Compare images…**, **Compare files…** (text) or **Compare documents…** (Word, Excel, PowerPoint, OpenDocument, RTF and PDF; needs [LibreOffice](#libreoffice)). When you drop exactly two folders, the menu shows **Compare folders…**. CtxDrop saves the result next to the first file or folder as `<first> vs <second>`, and copies a one-line summary to the clipboard.

Images: the result shows the first image, the different pixels in red with a box around them, and the second image. CtxDrop ignores small color changes up to the tolerance that you choose.

![Two versions of a web page compared: the difference panel marks the changed text, the button whose color changed and the removed picture in red](docs/images/compare-images.png)

Text and documents: the result is a side-by-side report that highlights the changed words. It uses the light or dark mode of Windows. You can also choose a unified `.diff` file. CtxDrop compares only the text of documents:

- **Word, OpenDocument, RTF**: the text.
- **Spreadsheets**: all sheets, with one line for each row and the cell values as they show. CtxDrop does not compare formulas, formatting or charts.
- **Presentations**: the text on each slide. CtxDrop does not compare speaker notes.
- **PDFs**: the text on each page, in reading order. A scanned page is a picture of text, so it has no text to compare.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/compare-text-dark.png">
  <img src="docs/images/compare-text-light.png" alt="Two drafts of a Word document compared side by side: changed lines in red and green with the changed words highlighted, and an added line">
</picture>

Folders: the result shows the files that are in only one folder, the files that changed, and the number of files that are the same. For small text files (a maximum of 100), it also shows the changed lines in sections that you can expand. CtxDrop compares files of the same size byte by byte. You can turn this off to compare only the size and the modified time. This is much faster on large folders. CtxDrop skips hidden files and system files, as it does when you drop a folder.

## Output rules

- By default, CtxDrop writes the output next to the source file (`outputLocation`: `beside`, `subfolder`, or `folder`).
- CtxDrop never writes over a file. If a name is in use, it adds `_2`, `_3`, and so on.
- CtxDrop writes to a temporary name (`name.ctxdrop-xxxxxx.partial.ext`). It renames the file only when the job is successful and the file is not empty. A failed or canceled job leaves no files.
- If CtxDrop cannot write to the source folder, the output goes to `Documents\CtxDrop Output`.
- CtxDrop stops before it starts if the drive has less than 64 MB of free space. When it extracts files, it keeps 5% of the drive free (minimum 64 MB, maximum 1 GB). If the drive becomes too full, it stops and shows a message.
- **Browse ZIP and select files**: inspect a bounded ordinary ZIP and explicitly review selected-only extraction into a new local NTFS folder. [Limits and safety details](docs/ZIP-SELECTION.md).
- **Compress to .zip / .tar.gz**: if a different program locks a file, CtxDrop does not put that file in the archive and names it in the result. The other files go into the archive. CtxDrop includes files that are open but shared, for example a log that a program writes to.
- After a crash or a forced exit, temporary files can stay (decoded images in `%TEMP%\CtxDrop`, LibreOffice work folders, FFmpeg downloads that did not complete). At the next start, CtxDrop deletes these files when they are older than one day.
- When an image action writes a JPG or TIFF file, it keeps the date taken, the camera and lens, the exposure, the author, the copyright and the caption of the photo. CtxDrop reads HEIC/AVIF metadata through FFprobe when FFprobe is available. It never copies the GPS location, maker notes or serial numbers. CtxDrop applies the rotation to the pixels, so that the photo stays upright. PNG, WebP, thumbnails and combined images do not get this metadata. **Strip metadata** removes all metadata.
- CtxDrop works offline only. It does not open a file that is not stored on this computer (an online-only cloud file). Download the file first.

## FFmpeg

Video, audio, WebP, HEIC and AVIF actions need FFmpeg. FFmpeg is not included with CtxDrop because it is large and has its own license (GPL). Without FFmpeg, these actions still show, with the mark "needs FFmpeg". When you choose one of them (or right-click the drop target → **FFmpeg not found — install…**), CtxDrop shows these options:

- **Download FFmpeg (~114 MB)**: CtxDrop gets the known [FFmpeg 9.1 essentials build](https://github.com/GyanD/codexffmpeg/releases/tag/9.1) from the GitHub releases of Gyan over HTTPS. If the SHA-256 value or the size is different from the values in CtxDrop, CtxDrop does not use the download. CtxDrop makes sure that the program runs. Then it keeps `ffmpeg.exe`, `ffprobe.exe` and the license in `%LocalAppData%\CtxDrop\tools`. CtxDrop downloads nothing until you click this option. If `ffprobe.exe` is missing (an install from an older CtxDrop), Settings shows "FFmpeg found, but ffprobe is missing — repair…", and `CtxDrop.exe ffmpeg install` downloads FFmpeg again to add it. To remove FFmpeg, delete that folder.
- **Locate ffmpeg.exe…**: use a copy that you already have.
- **Copy winget command**: `winget install --id Gyan.FFmpeg -e`.

CtxDrop looks for FFmpeg in this sequence: the path in the settings, the folder of the exe, `%LocalAppData%\CtxDrop\tools`, then PATH, WinGet, Chocolatey and Scoop. The built-in Windows GDI+ reads and writes PNG, JPG, GIF, BMP, TIFF and ICO.

## LibreOffice

For document conversions, CtxDrop runs the free [LibreOffice](https://www.libreoffice.org) office program in the background. It runs without a window and with a temporary profile, so it operates also when you have LibreOffice open. LibreOffice is not included, and CtxDrop never downloads it (~350 MB). Install it yourself, for example with `winget install TheDocumentFoundation.LibreOffice`.

- Until you install LibreOffice, the document actions have the mark "needs LibreOffice". When you choose one, CtxDrop tells you where to get LibreOffice.
- CtxDrop looks for LibreOffice in `officePath`, `Program Files\LibreOffice`, Scoop and PATH.
- Images to PDF and all text and data conversions are built in. They need no other program.
- A conversion can take 5 minutes, plus 2 minutes for each 10 MB of input (maximum one hour). After that time, CtxDrop stops LibreOffice.

## Languages

English, Español, Français, Deutsch, Italiano, Português (Brasil), Русский, 日本語, 한국어 and 简体中文. By default, CtxDrop uses the Windows display language. To change the language, use one of these methods:

- Right-click the drop target → **Language**.
- Run `CtxDrop.exe language <code>`.
- Set `"language"` in the settings file (`auto` = the Windows language).

The output of the command line and MCP is always English, so that scripts and AI tools can read it the same way every time.

## AI tools (Claude, Codex, ChatGPT and others)

You can use CtxDrop from AI assistants and by hand:

- **MCP server**: `CtxDrop.exe mcp` (stdio). Claude Code: `claude mcp add ctxdrop -- "C:\path\to\CtxDrop.exe" mcp`. In the right-click menu of the drop target, **AI tools** copies the setup for Claude Code, Claude Desktop/Cursor/VS Code (JSON) and Codex (TOML), with the correct path in it.
- **CLI with JSON output**, for agents that can run commands (Codex, ChatGPT with a shell, scripts): `CtxDrop.exe actions --json`, `CtxDrop.exe run video.gif clip.mp4 --set fps=12 --json`, `CtxDrop.exe detect --json`, `CtxDrop.exe ffmpeg status --json`, `CtxDrop.exe libreoffice --json`. The exit codes do not change between releases: 0 ok, 1 failed, 2 usage, 3 FFmpeg is necessary, 4 LibreOffice is necessary.
- `CtxDrop.exe guide` shows the full guide for agents. It is also in [docs/AI.md](docs/AI.md).

CtxDrop never writes over a file. The menu, the CLI and MCP use the same action ids, parameters and error codes.

## Settings

Use the icon-and-text sidebar for **Appearance**, **Drop Box**, **Shortcuts**, **Tools**, **Files** and **Updates**. The selected page uses the current accent and settings sit in outlined groups. Close stays visible. Compact windows use labeled subpages instead of scrolling through every setting. Appearance has separate **Menus & Windows** and **Drop Box Theme** pickers, with the existing Idle/Ready preview beside them. Drop Box keeps size, style and whole-tile opacity together. Changes still apply immediately; switching pages does not save a setting or run a setup action.

The settings are in `%AppData%\CtxDrop\config.json`. The file can have comments and trailing commas. If you put a file with the name `CtxDrop.portable` next to the exe, CtxDrop keeps all its files next to the exe.

If the settings file has errors, CtxDrop never writes over it. CtxDrop uses the default settings and shows this in the menu. While the file has errors, or while CtxDrop cannot write to it, a setting that you change applies until CtxDrop closes, but CtxDrop does not save it:

- The drop target tells you one time and offers to open the file.
- The menu shows a warning.
- `CtxDrop.exe language` fails with `settings_not_saved` (exit 1).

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
  "theme": "glass",                  // glass, system, skeuomorphism, flat, neumorphism, material, polymorphism, neubrutalism (saved old ids still work)
  "tileTheme": "glass",
  "glassBackgroundOpacity": 80,       // 40–95%; glass tint only, separate from dropTarget.opacity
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

A custom command gets an argv array (`{input} {output} {inputDir} {name} {stem} {ext}`). CtxDrop does not use a shell, so a file name cannot add commands. `{output}` is the temporary path. CtxDrop renames it when the command stops without an error.

**Check for updates** (Settings → Updates) asks GitHub for the latest release only when you click it. If that release is newer, CtxDrop shows its download page. Nothing runs in the background, and CtxDrop does not download or install anything. The request sends only `CtxDrop/<version>` as its User-Agent. Optional Umi-OCR actions also contact the configured loopback HTTP service. External tools have their own network behavior; see [optional engines](docs/OPTIONAL-ENGINES.md).

## Limits

- Explorer sends dropped files on one command line, with a maximum of 32,767 characters. With hundreds of long paths, Windows does not start CtxDrop. Drop the folder, or use the floating drop target, which does not have this limit.
- If CtxDrop runs as administrator, Windows stops drops from Explorer. The drop target shows a warning. Use Choose files….
- HEIC/AVIF decoding depends on your FFmpeg build.
- Text actions (encoding, line endings, sort, case, extract, JSON/CSV, subtitles, word count, encode/decode) accept files up to 64 MB. For a larger file, CtxDrop shows a message and does not start, so that it does not use all the memory.
- Compare folders: a maximum of 200,000 files in each folder. A drop stops after `maxFolderFiles` files (2,000 by default). If the first folder has that many files, CtxDrop does not see the second folder and does not show Compare folders. For very large folders, set `maxFolderFiles` to a larger value in the settings.
- Comparisons: the `.diff` output is for people to read. CtxDrop makes all line endings the same and does not add a "no newline at end of file" marker. Thus `patch` or `git apply` can apply the file incorrectly.
- Images: a maximum of 100 megapixels (for example 12,000 × 8,000), for the dropped image and for the new image. For a larger image, CtxDrop shows a message and does not start.
- Comparisons: text up to 64 MB and 2 million lines. When two texts have more than 4,000 different lines, CtxDrop shows all lines between the common start and the common end as replaced. Thus the +/− counts are larger than the smallest possible counts.

## Releasing

1. Commit the version in `Directory.Build.props` and reviewed notes in `CHANGELOG.md`. Use stable, beta or rc. Use clean `main` with passing checks and independent review.
2. In **Actions → Release → Run workflow**, choose **stage** and enter the committed version. The run checks all five packages and uploads one `verified-release-<version>` artifact. It does not tag or publish. Use a new dispatch if a stage fails.
3. Download Setup from that artifact and compare its SHA-256 with the run summary. Test that Setup on an isolated Windows 11 system. In **Settings → Apps → Installed apps**, remove the updated app. Choose **No** when asked to delete app data. Make sure the settings, downloads and files that Setup did not install are still there.
4. With `main` unchanged, run **Release** again. Choose **promote**, enter the same version, stage run ID, archive SHA-256 and tested Setup SHA-256, and select **Windows Settings verified**. This run checks the whole staged archive before publishing. It does not build new files.
5. Check the published tag and asset hashes. If main moved, the artifact expired, or a hash differs, stage and test again. Do not replace an existing release asset.

The five binary assets are the Windows Setup installer, PortableApps `.paf.exe`, MCP `.mcpb`, standalone Windows archive and optional background-removal archive. Releases also contain `SHA256SUMS`. Beta and rc are prereleases. Tags alone do not publish.

For local build checks, use the pinned installer tool with `tools/package.ps1` and use `tools/package-desktop.ps1 -Runtime win-x64 -IncludeBackgroundRemoval` for the other Windows archives. Use the hosted stage and promotion steps for releases.

Layout: `Core/` (ingest, detection, actions, jobs, FFmpeg, image operations; no UI), `Platform/` (Win32, single instance, shell), `UI/` (menu, drop target, options dialog, theme). The log is at `%LocalAppData%\CtxDrop\ctxdrop.log`.

The next plans are in [ROADMAP.md](ROADMAP.md).

## License

[MIT](LICENSE) © 2026 Sean Shaffer. FFmpeg is not included. It is a separate program with its own license (GPL for the build that CtxDrop can download). CtxDrop downloads it only when you tell it to.

</details>

<details>
<summary>Build, tests and automation</summary>

## Build

```powershell
dotnet test CtxDrop.slnx
./tools/publish.ps1      # dist/CtxDrop.exe (self-contained, ~50 MB) and dist/CtxDrop-lite.exe (~0.4 MB, needs .NET 10 Desktop Runtime)
./tools/package.ps1 -Wix C:\tools\wix.exe -RequireInstaller
./tools/make-icon.ps1    # regenerates the app and PortableApps icons from DropGate.svg (needs Inkscape)
```

You need the .NET 10 SDK (the version is set in `global.json`). The version number and metadata are in `Directory.Build.props`.

Use WiX 5.0.2 to build the standard MSI from `installer/CtxDrop.wxs`. The MSI accepts stable versions with three numeric parts. Do not use a beta or release-candidate version as a stable MSI version. Without `-Wix`, `package.ps1` makes only the PortableApps package and MCP bundle. The source for the old EXE stays in the repository for migration tests.


The translations are in `src/CtxDrop/Localization/<code>.json`. The English text is in the code, as the fallback text. The tests fail if a language does not have a key or a `{0}` placeholder.

</details>
