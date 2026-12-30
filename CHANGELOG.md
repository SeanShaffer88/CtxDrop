# Changelog

All notable changes to CtxDrop. Versions follow [Semantic Versioning](https://semver.org).
The release workflow copies the section matching the tag into the GitHub release notes.

## [Unreleased]

## [1.13.0]

### Added

- **Browse TAR contents**: review the names, file/folder types and sizes in one ordinary local, uncompressed USTAR archive from the desktop menu. Search the list or close it without extracting any file. The reader accepts a bounded archive on local NTFS (128 MiB input, 120 MiB total declared payload and 2,000 entries), refuses unsafe names, unsupported records, links, cloud-only or changed inputs, and has a time limit. It does not verify member payloads, save a report, copy content to the clipboard, or invoke an external engine. This is not a full archive explorer or selective TAR extraction.

### Safety

- **7-Zip extraction is unavailable in this candidate.** The existing broad extraction action previously could treat a nonzero tool exit as success when a partial output folder existed. Keep its stable action ID, archive.extract7z, and explicit safety reason in the unfiltered catalog, but refuse execution in the desktop menu, CLI, MCP, watches, saved chains and resumed runs. Saved chain definitions are retained; the application does not silently skip the blocked step. Existing supported ZIP/TAR routes and 7z compression are unchanged by this hold.

### Scope

- The new TAR browser is desktop-only; it is not an executable CLI/MCP action, saved run or watch/chain operation. The internal raw 7z research contract is not connected to the application or an actual decoder. Broad 7z extraction remains unavailable until its independent archive/output safety checks pass. No new extraction engine, selective TAR extraction, parallel ZIP speedup or archive repair is claimed.

## [1.12.0]

### Added

- **Inspect drive** in the tray menu: choose one literal local fixed-drive letter, then inspect its file system, capacity, free space and space available to the user. The command will not search drives or files, change a volume, or save a report. Other drive types, aliases and inconsistent mappings are refused. Cancel discards an unfinished result even if Windows returns metadata later.

### Fixed

- Redact backslash-escaped quotes and incomplete quoted credentials in recognized diagnostic fields. A truncated quoted credential now hides the remaining diagnostic text rather than exposing its suffix. This remains best-effort; review log excerpts before sharing.

- Verify the number of decoded bytes and CRC-32 of each extracted ZIP file or selected CBZ page before saving the completed folder. Cancel during a large member. An invalid member does not publish earlier files in the same folder. Existing output and the original archive remain unchanged. The existing archive format and resource limits are unchanged; this is not complete validation of compressed stream metadata.

## [1.11.0]

### Added

- **Browse ZIP and select files**: inspect the names, type, packed size and decoded size of members in one ordinary ZIP, search and select individual files or explicit folders, and review the exact new output folder before extraction. Existing output and the original ZIP remain unchanged. The desktop-only action accepts local ordinary unencrypted Store or Deflate ZIPs up to 128 MiB, with ASCII names, 120 MiB total decoded payload, 16 MiB per member, and up to 2,000 entries. Selected output requires an existing local NTFS folder. Unsupported ZIP records, ambiguous names, links, unsafe paths and expansion limits are refused.
- Bind the reviewed selection to the archive content hash and exact output directory identity; recheck before extraction, check selected lengths and CRCs in private staging, verify the resulting tree, and publish the checked folder without replacing another file. Review again if the archive or destination changes. Cancellation does not publish a completed folder; private selections do not resume automatically.
- The review window fits the monitor working area at the tested 100%, 125%, and 150% Windows display scales and supports keyboard filtering, selection and confirmation.

### Scope

- The existing whole-archive extraction compatibility route is unchanged. Selective ZIP browsing is not exposed through the CLI, MCP, watched folders or saved chains. ZIP64, encrypted/split archives, non-ASCII paths and unsupported metadata are outside the new action's scope. Selective 7z extraction and parallel compression improvements are deferred. No speed improvement is claimed.

## [1.10.1]

### Fixed

- Refuse media outputs when the configured FFmpeg check cannot finish. Bound audio and video metadata probes by time and decoded output; report incomplete verification instead of publishing an unproven file.

- Keep watch-folder diagnostics free of file names, folder paths and exception messages. Log stable event codes and exception types instead.

- Require explicit retry when an interrupted run has no reliable result record. Retain its complete saved queue until an atomic replacement succeeds.

- Check a completed regular-file output's saved identity and metadata before treating it as finished during recovery. Hold missing, changed or unverified outputs for explicit review; do not retry partial publication as a clean failure.

- Record the selected recovery inputs as uncertain before restarting. If the run history cannot be saved, keep the queued inputs and refuse to start.

## [1.10.0]

### Fixed

- Update YamlDotNet to 18.1.2, the patched version for [CVE-2026-142212](https://github.com/advisories/GHSA-r5w3-c3gf-w53h).

- Pause the FFmpeg subtitle format converter (`sub.convert`) and saved chains that use it. The built-in SubRip (SRT) to WebVTT and WebVTT to SubRip actions and subtitle timing changes still work.
- Protect the selected input during AVIF conversion with a guarded private copy. PNG, JPEG, BMP, TIFF, WebP and GIF use explicit single-frame decoders with a 64 MiB input limit. AVIF conversion does not currently accept HEIC or HEIF input.
- Add a selectable subtitle track to a new MP4 without changing either original. Select one local MP4 up to 256 MiB and one valid UTF-8 SRT or WebVTT file up to 2 MiB. It refuses ASS, other containers, aliases and extra selections. Picture and sound remain stream-copied; the output remains a separate `_subbed.mp4` with selectable text.

- Include non-caching discovery metadata required by modern MCP clients.

### Added

- The Windows CLI command `sort-preview` suggests categories from local file evidence without moving or renaming files.
- Press F1 for shortcut help in the Drop-Box or action picker.
- Save a source file’s approximate code structure as a separate JSON report with `text.code.structure` in the desktop menu, CLI, or MCP. Never runs the source.
- Use `drive-info` to read the filesystem and space totals for one explicitly selected fixed local Windows drive. It does not scan the drive or save a report.
- Convert ordinary ZIP files and folders directly to uncompressed USTAR. The new TAR retains member names, folder entries, and file bytes, but uses fixed dates and permissions and does not copy other ZIP metadata.
- Start MCP with `--restricted` and repeated `--allow-root` folders for bounded local text and existing bundle reads. Empty roots deny file access. Other operations are refused before settings, packs or optional engines load. Existing MCP mode stays unchanged. Windows fixed local NTFS folders are the qualified scope; this is not an OS sandbox.

## [1.9.0] - 2026-12-19

### Added

- Read English text from one frame in a local Windows MP4. Choose a timestamp; CtxDrop saves a separate text file using installed FFmpeg and Tesseract.
- Inspect one selected folder from the Windows tray. Lists relative names, empty folders, and possible temporary files without changing them.
- Inspect local TTF and OTF font family and style without installing or rendering the font. The desktop, CLI, and MCP use the new action ID `file.font.metadata` and write a separate JSON report.
- Warn when an explicitly selected file name suggests keys, passwords, or other secrets. The menu and dry run do not read the file for this notice or block its actions.
- Export and review-import five appearance preferences without transferring paths, private data, or other settings.
- Optionally skip an existing preferred filename in CLI and MCP plans and runs for five TXT conversions. Keep-both remains the default.
- Offer a desktop PDF OCR hint when bounded local evidence confirms an image-only layout. The hint never starts OCR or downloads tools.
- Choose a local folder for an eligible desktop batch without changing the default. A reviewed retry keeps its chosen folder.
- Save a plain-text transcript from supported local audio or video on Windows. Requires existing whisper.cpp, FFmpeg, and a model; never downloads them or changes the source.
- Preview output name conflicts in desktop batches for five TXT conversions. Keep Both uses new names; Skip Conflicts leaves occupied names alone. Neither replaces a file.

### Changed

- Label PNG conversion as one 8-bit-per-channel still and WebP conversion as one lossy still. Choose WebP quality (0–100) in the menu, CLI, or MCP. Defaults are unchanged: 85 in the native Windows app, or the existing image-quality setting in the standalone cross-platform runtime.
- Job execution errors and rejected outputs write short diagnostic codes instead of file paths or exception text. Resume still keeps the local paths it needs. This does not remove earlier logs.

## [1.8.0] - 2026-12-19

### Added

- Inspect Windows MSI product codes, version, and language in a separate JSON report without running the installer.
- Show applicable, runnable favorites at the top of the action menu without duplicate entries. Searching still uses the normal category paths.
- Search Settings. Press Ctrl+F, search visible setting labels and section names, and press Enter to jump to the setting.
- Correct drift in SRT and WebVTT subtitles by scaling cue times and then applying a fixed offset. Saves a new subtitle file and leaves the source unchanged.
- Opt in to measured output SHA-256 and byte counts in CLI JSON or MCP run results. Nothing extra is written beside the outputs.
- Convert one YAML mapping to TOML with an explicit offline two-step route. The intermediate JSON stays in memory, and the original file is not modified.
- Convert uncompressed USTAR files to ZIP without extracting their entries. Only ordinary files and folders are supported; archive metadata is not copied.
- Save a searchable PDF's text layer as standalone HTML or editable Word text. These offline actions do not preserve formatting, images, or layout, and do not run OCR. They are available on the desktop, CLI, and MCP.
- Add a Windows CLI folder inventory with relative paths, empty-folder and temporary-name hints, bounded link-safe scans, and optional non-overwriting JSON output.

### Changed

- Refuse protected Windows folders and ambiguous paths when writing outputs or moving, renaming, or sending files to the Recycle Bin. Dry runs report known path refusals without creating folders.
- The Move review now explains that a completed Move is not a CtxDrop Undo operation. An in-flight failure can still roll back; backup-based Undo for supported actions is separate.

## [1.7.0] - 2026-12-19

### Added

- Inspect Parquet schema and row counts in the menu, CLI or MCP. The report reads the footer only; it does not export data rows or statistics from their values.
- Inspect Windows and internet shortcuts offline. Reports omit the target, paths, credentials and icons; nothing is opened or resolved.
- CLI and MCP action discovery show five direct CSV/TSV and TXT conversion routes with input evidence and fidelity notes. This does not run a conversion or use hidden fallback routes.
- Review ordinary multi-file outputs in the Windows menu before a run. The review shows the selected and skipped files and example names where known without creating files or changing the queue.

### Fixed

- Copy a failed job’s error code without copying file names, paths or tool messages. Local error details are still visible.
- The desktop shows Working when progress is not measured. The batch display uses reported file counts, and the overall bar uses finished jobs. Neither invents a time estimate.
- The generated coverage explicitly counts registered IDs, not visible or successful actions on every computer.
- Cross-drive Move keeps the source when Windows cannot verify its data streams or when extra streams are present. It preserves the last-modified time on supported moves and still never overwrites the destination.
- Searchable text PDFs use Gregorian metadata dates even when Windows displays another calendar.

## [1.6.0] - 2026-12-19

### Added

- Hold the configured shortcut and click empty Desktop or Explorer folder space to choose files, paste from the clipboard, or copy the current path. The clipboard is read only if you choose Paste.
- Preview an action with the CLI plan command or the read-only MCP ctxdrop_plan_action tool. It shows which files are accepted or skipped and estimates output names and conflicts where possible. It warns if running an action may change the originals.
- Reset an action's last-used options from its Windows options dialog without deleting named presets.

### Fixed

- Action discovery reports when a folder scan hits its file limit.
- A run-specific output directory does not change the next run's default.
- A first-launch plan does not create outputs, destination folders, or a new configuration file.

## [1.5.0] - 2026-12-19

### Added

- List SQLite tables and views as JSON. Export a named stored table to CSV, TSV, JSON, JSON Lines, YAML, Excel, HTML, or Markdown. Leave the table name blank for a standalone single-table database.
- Convert TSV, JSON Lines, YAML, and Excel to Markdown tables. Convert XML structure to YAML.
- Find the 14 new actions under **Convert > Data**, on the command line, and through MCP.
- Convert JSON or YAML to INI, JSON to TOML, and one visible Excel worksheet to SQLite.
- Create TAR.BZ2 and TAR.XZ with local 7-Zip under **File > Compress**.
- Use **Open with** to choose a Windows app for one selected local file.

### Changed

- Find 7Z under **File > Compress**. Subtitle conversion and timing now appear together under **Subtitles**.
- Detect SQLite content before showing its tools, including recognized `.db` files.
- Keep null values and numeric types in SQLite-to-JSON and SQLite-to-YAML exports. CSV, TSV, Excel, HTML, and Markdown are text-table exports.

### Deprecated

- Nothing deprecated.

### Removed

- Nothing removed.

### Fixed

- No separate fixes in this release.

### Security

- Read SQLite from an isolated copy without writing to the source. Reject live journals, executable schema objects as exports, and unsupported binary cells.

## [1.4.0] - 2026-12-18

### Added

- Convert flat JSON and JSON Lines records to Excel. Keep cell values as text.
- Export one visible Excel worksheet to JSON, JSON Lines, or a standalone HTML table. Use stored values, not recalculated formulas.

- Convert CSV, TSV and Excel to YAML. Keep stored cell values as text.
- Convert YAML lists to JSON Lines, CSV, TSV, HTML tables, Excel, or SQLite.
- Convert JSON and JSON Lines to SQLite. The database stores every field as text. All 16 actions also work through MCP.

### Changed

- No changes in this category.

### Deprecated

- Nothing deprecated.

### Removed

- Nothing removed.

### Fixed

- No fixes in this release.

### Security

- No security changes.

## [1.3.0] - 2026-12-18

### Added

- Add 16 offline conversions for CSV, TSV, JSON, JSON Lines, INI, and Excel. Convert TSV to Excel or SQLite, export Excel sheets to TSV, create HTML tables, and convert INI to JSON or YAML.
- Find the new actions under **Convert > Data** in the Windows app or through MCP. Conversions keep source files unchanged and never overwrite existing output.

### Changed

- No changes in this category.

### Deprecated

- Nothing deprecated.

### Removed

- Nothing removed.

### Fixed

- No fixes in this release.

### Security

- No security changes.

## [1.2.0] - 2026-12-18

### Added

- Convert TXT to a standalone HTML page or a searchable PDF without Office. The PDF converter reports unsupported text rather than dropping characters. Use HTML when that happens.
- Convert CSV to an Excel workbook or SQLite database. Excel output keeps leading zeros and formula-like values as text.
- Convert one visible Excel worksheet to CSV. The converter exports stored values, not formatting, and does not recalculate formulas.
- Convert CSV and TSV in either direction, TSV to JSON, and JSON Lines to CSV.
- Convert JSON and JSON-compatible YAML in either direction, and XML structure to JSON.
- Extract the text layer from PDF to TXT without Poppler or Office. Scanned pages still need OCR.
- New conversions are available in the Windows app and the MCP bundle. They leave source files unchanged and do not overwrite existing files.

## [1.1.0] - 2026-12-18

### Added

- Convert a plain TXT file to Markdown, RTF, or DOCX without a document engine. Keep text literal in Markdown, or save an editable RTF or Word document. The output is a new file.


## [1.0.0] - 2026-12-18

### Added

- Add Glass (Windows) for new profiles. It follows Windows colors and accent, keeps text opaque, and uses a solid background when Windows effects are off or unavailable.
- Add Background Opacity (40-95%) for the glass tint. Saved themes, custom accents, and the separate tile opacity remain available. The settings contract adds the glassBackgroundOpacity key.
- Add a controlled Windows test tool for Explorer and Desktop hold-and-click checks. The results distinguish injected input from physical gestures.

### Changed

- Hold Ctrl + Alt and click a file to open its action menu when the gesture is on. It is on for new profiles. Existing profiles keep their saved choice.
- Organize Settings into six sidebar pages with grouped controls, compact subpages, and a Close button that stays visible. Keep theme previews and existing shortcuts and tool actions.
- Drop a file to see tools that apply to it. Search, favorites, and recent actions keep the category names.
- Use the per-user MSI, PortableApps, standalone Windows ZIP, or MCP bundle. The MSI keeps your settings and files when you remove CtxDrop. The optional background-removal engine has a separate download.
- Support Windows 11 x64 on the tested single-display setup. Physical mixed-DPI monitor transitions remain unqualified. The experimental Avalonia interface is not part of this release.
- Support English for 1.0. The nine other translations remain available as community previews, with native-speaker review pending.

### Fixed

- Add a Close button to the action menu.
- Show the file-click menu above Explorer. Keep Settings above the floating drop box.
- Keep action menu text readable when you change Windows display scale. Show one hint in the search box.
- Open CtxDrop from the PortableApps launcher on Windows 11 without a launcher settings error or an administrator prompt.
- Keep newer edits when you use Restore. If CtxDrop cannot safely put the original file back, it keeps the backup.

## [0.23.0-beta.3]

- CtxDrop works with files on this computer. It does not download a file that is stored only online.
- Restore keeps newer edits. If another file takes the old name during Restore, CtxDrop keeps both files and shows where to find them.
- On a local NTFS drive in Windows, Undo removes only outputs that CtxDrop can verify. It keeps outputs that older backups cannot identify and outputs on other drives.
- Use **Save a copy** in Backups to recover one saved original without replacing a file. Restore asks you to confirm. Press Enter to cancel. If CtxDrop cannot restore an original, it keeps the backup and does not remove the outputs.
- The Drop Gate icon appears on the drop box, in Windows, and in the PortableApps installer and launcher. Drop and Release work as before.
- Retry failed files from the results. Drag or copy completed files to another app.
- Search for an upload limit to find the image and video size actions. Results show the exact saved size.
- Drop or paste text and links without first saving a file. Choose a copy action, or save the text to use file actions.
- The JPG actions keep the lens name and maker. Photo details from sources such as iPhone HEIC show the correct numbers.
- Behind the scenes: the Avalonia preview has Restore in Backups. The project adds credits and an audit record.

## [0.23.0-beta.2] - 2026-12-12

- The uninstaller keeps files that Setup did not add to the install folder.
- Press Enter or choose No to keep your settings and downloads. Choose Yes to remove them.

## [0.23.0-beta.1] - 2026-12-12

- The Extract context actions remind you to review file text before you share it. Use List PDF form fields for names and types without the answers.
- List the fields in an interactive PDF form. CtxDrop saves the names and types in a new file. It does not save the answers.
- PDF edits preserve Gregorian dates in document and XMP metadata under regional calendars such as Arabic (Saudi Arabia), without changing your language or regional settings.
- Ordinary PDF context excludes form dictionaries and their answers. A separate PDF action or explicit per-request option can include visible supported form values; hidden, password, signature and file-upload fields remain excluded.
- Turn an image 180° or flip it from top to bottom. CtxDrop saves a copy and keeps the original.
- Keep or remove lines that contain text you enter. CtxDrop saves the result in a new file. If no lines remain, it saves nothing. The original does not change.

- **Action previews and keyboard focus**: the complete category tree stays available on first drop. A read-only preview describes the selected action and an example output path. Enter on Settings or a toolbar control activates that control rather than a previously selected file action.
- **Six design themes**: Choose Skeuomorphism, Flat Design, Neumorphism, Material Design, Polymorphism, or Neubrutalism. Set the menus and Drop-Box separately. Your saved colors, size, and position stay the same. The Drop-Box shows only an icon by default. Turn on **Show label** to display **Drop**. The label changes to **Release** when you can drop files. Stronger text contrast makes the label and action menu easier to read.

- **Contextual cascading menus**: related conversion, resize, rotation, extraction and other variants remain inside categories. Search preserves ancestors, mixed drops keep exact eligible subsets, and universal utilities remain separated at the bottom. Menu-specific bounded content evidence rejects mismatched binary/document extensions without changing the existing CLI detection contract. Missing tools remain disabled in the appropriate submenu.
- **File-management toolbar**: icon-only Copy files, Move, Rename, Properties and Delete controls replace keyboard-hint text. Tooltips and accessible names identify the controls. Mutations use the displayed file snapshot and explicit review; Delete uses the platform trash and never falls back to permanent deletion.
- **Managed background removal**: an original bounded CPU evaluator replaces the optional native ONNX Runtime dependency for the documented U2netp profile. It preserves model SHA-256 verification and transactional PNG output, without shipping models or VC140 redistributable DLLs. Unsupported models fail locally. Framework-dependent and NuGet consumers need .NET 10; the separate Windows archive includes the standard runtime.
- **System appearance and resizing**: new launches follow system light/dark appearance and accent colors unless an explicit override is saved. Raised and recessed surfaces use a restrained skeuomorphic design with a solid high-contrast fallback. Ctrl plus wheel over the floating tile resizes it proportionally, clamps its position, and saves logical dimensions. Locked and non-tile targets retain their sizing behavior.
- **Cited context bundles**: enhanced PDF tables/forms/annotations, semantic RTF/HTML, data profiles and Parquet, heuristic code outlines, timestamped speech/silence and optional scene-frame OCR, bounded recursive archive extraction, literal local search, and named schema projections with citations and explicit fields requiring AI reasoning. Desktop bundle search/projection actions share the CLI/MCP operations.
- **Expanded utility library**: image crop/effects/adjustments/logo/colors/photo details, QR/barcode reading and generation, PDF page/password/metadata/watermark/embedded-image/form operations, loudness targets, speech preparation and video crop/flip/subtitle/contact-sheet/scene tools. New operations retain resource limits, cancellation, output verification and source-preservation contracts.
- **Optional local engines**: explicit adapters for whisper.cpp, Umi-OCR, MinerU, Real-ESRGAN, LanguageTool and Demucs. Background removal uses a separately packaged ONNX executable. Engines and models are separately supplied; application execution never downloads them implicitly. Private password-file inputs are masked and excluded from saved defaults, history, backups and recovery.
- **Windows-only delivery**: the native Windows host remains the released interface. The standalone Windows archive includes the CLI, self-contained runtime and notices. Useful shared modules and experimental portability source remain development code. Linux/macOS release artifacts are not produced. Recovery reviews saved work without starting it automatically.
- **MCP compatibility**: additive 2026-07-28 stateless request metadata and server discovery coexist with the legacy initialization protocol and official SDK tests.
- **State isolation**: portable shortcut synchronization and temporary cleanup stay inside their intended boundaries; foreign-installation shortcuts are preserved. Test output markers isolate subsequent test configuration and history from normal app state.

- **More text utilities**: sort by line length; keep or remove lines by text or a regular expression; normalize white space; wrap and unwrap paragraphs; add a line prefix or suffix; replace with a regular expression; strip common Markdown syntax; format and minify XML; convert CSV and JSON objects into Markdown tables. The word count includes reading time and frequent words for files up to 4 MB. New transforms preserve original files and reject results that exceed their limits. The CLI and MCP action contract gains eight action ids; existing ids and parameters do not change.
- **YAML, privacy and document helpers**: format YAML as blocks or compact flow, hide emails, phones and Luhn-valid card numbers by rules, make a Markdown table of contents, list links, and convert Markdown to EPUB through optional Pandoc. YAML removes comments and explicitly rejects aliases, anchors and custom tags. EPUB uses Pandoc sandbox mode and refuses resource warnings, so it never fetches linked images or other remote content. The action contract gains six more ids. YamlDotNet 18.1.1 is pinned and its MIT license ships with the app.
- **Photo details find repaired ffprobe**: HEIC and AVIF photo details use the shared ffprobe lookup, including the tools cache.
- **Repair an FFmpeg install that has no ffprobe**: some actions need `ffprobe.exe` (chapters, audiobooks, joins, shrink to a set size, and context from audio and video), but an FFmpeg install from an older CtxDrop can have only `ffmpeg.exe`. Now `CtxDrop.exe deps` and `CtxDrop.exe ffmpeg status` show when ffprobe is missing, and `ffmpeg status --json` has `ffprobe` and `complete`. `ffmpeg install`, the MCP install tool and the installer step download FFmpeg again when ffprobe is missing. Settings shows "FFmpeg found, but ffprobe is missing — repair…". CtxDrop also finds ffprobe in its tools folder when it uses an FFmpeg from a different folder.
- Export PDF comments and highlights to a JSON file with page numbers. The PDF does not change.

- **Context for audio, video and subtitle files**: "Extract context" and `ctxdrop_extract_context` read `.srt` and `.vtt` cues and media details, chapters and text subtitle tracks, with time citations and safe descriptive tags. Audio and video need FFmpeg with ffprobe. Basic extraction does not transcribe speech by default; enhanced bundles can explicitly use a separately supplied local whisper.cpp engine and model.
- **Tracked changes in OpenDocument text files**: "Extract context" now reads the tracked changes in `.odt`, `.ott` and `.fodt` files, as it does for Word. Each insertion and deletion is a "change" part with the author, for example `Ana inserted: "January"`, at the paragraph where the change is. Before, CtxDrop ignored these changes and gave a note.
- **Context for more archive types**: "Extract context" and `ctxdrop_extract_context` now list the files in 7z, RAR, TAR, .tar.gz, .tar.bz2 and .tar.xz archives, with their sizes and CRC-32 values where the format has them. Default archive context reads the file list without 7-Zip. Optional bounded recursive context can read supported entries. A password-protected archive gives a clear message. This uses SharpCompress (MIT license), the first library that CtxDrop includes; its license is in `THIRD-PARTY-NOTICES.txt` beside `CtxDrop.exe`.

## [0.22.0] - 2026-12-10

- **Context objects for AI tools**: two new actions, "Extract context (JSON)" and "Extract context (Markdown)", and a new MCP tool, `ctxdrop_extract_context`. They read a file into parts (headings, paragraphs, lists, tables, code, archive entries). Each part has its location in the file: a line range, a paragraph, a table row, a CSV row range or a path in the archive. An AI tool can use these locations to cite its answers. The schema is `ctxdrop.context/1`, and the file id is the SHA-256 of the file. The file types are text and code files, Markdown, CSV and TSV, Word `.docx`, PowerPoint `.pptx` (slide titles, text, table rows and speaker notes), Excel `.xlsx` (rows cited as cell ranges, for example `Totals!B1:D50`), OpenDocument `.odt`, `.ods` and `.odp`, PDF (page text, with repeated headers and footers removed; this needs Poppler) and ZIP archives. Word and OpenDocument comments, Word tracked changes and speaker notes are separate parts, with a label in the Markdown version. Images give their size and photo details (never the location). When Tesseract is installed, CtxDrop also reads the text in images, with a pixel box for each paragraph, and the text of PDF pages that have no text layer. These parts have the tier "ocr". CtxDrop uses only local parsers, so the same file always gives the same result.
- **The program text follows Simplified Technical English (ASD-STE100)**: the menu, the Drop-Box, Settings, Manage, the action hints, the error messages, the CLI help, the MCP messages and the agent guide (`CtxDrop.exe guide`), the README and the other docs use short sentences, active voice and no contractions. For example, "Couldn't read those files" becomes "CtxDrop cannot read those files". "Shift subtitle timing…" becomes "Change subtitle times…", and "FFmpeg not found — set up…" becomes "FFmpeg not found — install…". Error codes, CLI words, MCP tool names and action ids do not change.
- **docs/COVERAGE.md comes from the catalog again**: `tools/CoverageGen` now writes the file directly, without details of the local computer. The counts were out of date (for example, Media has 50 actions, not 49). A new test fails when the committed file does not agree with the catalog.
- **A test keeps contractions out**: the tests fail when English UI text or an error message has "can't", "isn't", "it's" or a similar contraction.
- **Check for updates, only when you ask**: Settings has a new Updates section with the running version and a Check for updates button. A click asks GitHub for the latest release. A newer one is offered with its main changes and a button for its download page. An older or equal one says that you have the latest version. No connection, an error code or an unreadable answer each get a plain message. Nothing runs in the background, nothing is downloaded or installed, and only a page on this project's GitHub releases is ever opened. A test keeps the FFmpeg download and this check the only code that uses the network.

## [0.21.0] - 2026-12-10

- **The tray can stay visible while the Drop-Box hides**: show, hide, or reset the box; open Recent runs; pause watches; and control Always on top. Action previews explain skipped files and output names, and search accepts intent phrases.

- **Sample previews now play**: a Trim sample plays the real trimmed file in the window before the rest run. Play and Pause buttons sit under the picture. The facts line shows the result's duration, dimensions, and file size.
- **The GIF actions join the sample step**: Make GIF, Make small GIF, and Make GIF… can run one file first. The sample shows the real GIF in motion. The facts line shows its dimensions and file size.
- **A video that cannot play in the window still shows its result**: a frame from the output stands in for the picture. An Open button plays the file in the default player.
- **The watch rule preview names each output file**: a taken file shows the exact name the run will give its output. The preview plans the name with the run's own naming code and the rule's own settings. It does not guess.
- **The preview marks a taken name**: when the first name is in use, the row shows the moved name the run will pick. The row says that the first name is taken. Two files that plan the same name show apart in the same way.
- **The preview names one more skip reason**: a file that sits in the output folder now says so. The run skips such a file, and the preview no longer blames the action for it.
- **Runs save each file's result as its job finishes**: the record lands at once, not at the end of the run. A crash mid-run leaves an accurate record behind.
- **Resume trusts the record**: files the run already finished are skipped. Files that changed since the run are named in the prompt. Files with no recorded result run again only when you say so.
- **Manage gains a Recent runs tab**: the short run history sits beside Chains, Watch folders, and Undo backups. A picked run can open its outputs. Its failed files can run again with the same action and the same settings.
- **Resume keeps unfinished files pending**: a partial resume no longer drops the files you did not run. They stay in the saved run until you retry them or discard them.
- **A changed unfinished file waits for your choice**: plain Resume no longer reruns a file with no recorded result, even when the file changed. The prompt still names the change.
- **The Settings window fits a small screen**: the window never opens larger than the screen. The sections scroll when they do not fit. The Close button stays in place at the bottom.
- **The Manage window fits a small screen too**: it opens inside the screen and can shrink further. Each page list shrinks with it.
- **The tile size fields have their own spoken names**: a screen reader now hears Width and Height. The two fields no longer share the one name Size.
- **A layout proof runs in CI**: a script drives the real Settings window at a small size. It checks the scroll, the Close button, the Tab key path, and the spoken names. It runs the checks in English and in German.
- **HEIC and AVIF dates stay as taken**: the date read through ffprobe keeps its clock time. It is no longer moved into this computer's time zone. The zone goes in the EXIF offset tag when the file names one.
- **Smaller source files**: the action menu window (`MenuForm`, 1,838 lines) is now seven files by phase (loading, running, sample, tools, window, layout), and the action handlers (`Handlers`, 1,430 lines) six files by file type (video, audio, image, documents, text, files). Nothing changed in behaviour: the compiled code has the same members and size.
- **A flaky test fixed**: a progress test waited a fixed 1.3 seconds for a timer and sometimes failed on a busy CI machine. It now waits for the progress itself.
- **Better with screen readers and high contrast**: with a Windows contrast theme on, the "Same as Windows" look now uses its colors. Moving through the actions with the arrow keys reads each one aloud, and the sample step reads its before and after sizes. The progress line reads as a percentage. The Manage window's tabs read as tabs, say which one is open, and switch with Left and Right. The search box, action list and previews have spoken names.
- **A stable contract for AI agents**: a test now compares the names agents and scripts depend on (action ids and parameters, MCP tools, CLI commands, exit codes, error codes, settings keys) with a saved copy. Renaming or removing one fails the build until the copy is updated on purpose, so such changes always show up here.
- **Tests also run in another time zone and language**: a second CI job moves the clock to UTC+9 and runs every test under German, Turkish and Saudi Arabic formats (decimal commas, day-first dates, the dotless i, a non-Gregorian calendar). Set `CTXDROP_TEST_CULTURE` to do the same locally. All tests pass in each.
- **A shorter README**: the README no longer opens with 15 releases of notes. A short "Latest" paragraph links the changelog and the roadmap. The build and release steps now name the files a release really holds: the installer, the PortableApps file, and the MCP bundle.
- **A new roadmap**: CI checks in other time zones and languages, a stable contract for AI agents, an accessibility pass on the newer windows, smaller source files, a manual update check, and two larger tracks: every dropped file as a structured, cited context object for AI tools, and a wider utility library in three tiers.
- **The test suite never prints**: the run-every-tool test used the real printer and clipboard. It now uses a stand-in. The stand-in is held per test, so tests that run side by side cannot reach the real printer either.

## [0.20.2] - 2026-12-09

- **The Settings window opens at once**: the FFmpeg check no longer runs while the window opens. The check runs after the window shows. Later opens use the result of the last check.
- **The Chains page shows its Create a chain button**: with no chain picked, the button now stands in place of the blank editor. A pick brings the editor back.
- **Themed lists and text boxes have no white border**: the painter takes the stock light edge off. The surface color marks the edge instead.

## [0.20.1] - 2026-12-09

- **The Settings and Manage windows now wear the dark theme on every control**: one painter walks each window and colors the whole tree. Lists, menus, and text boxes no longer stay white. Section titles no longer vanish. The picked row in a list wears the accent color.
- **The Settings sections are compact**: a bold title and spacing do the work of the old outlines. The window is only as tall as its content. No section stretches to fill empty space.
- **A live preview sits beside the Appearance controls**: the Idle and Ready squares are larger. They keep the tile's proportions. A new size control sets the tile size in the window, and the preview follows it at once.
- **The Manage window uses tabs at the top**: Chains, Watch folders, and Undo backups are tabs. The picked tab wears the accent color.
- **The Chains page shows a Create a chain button when no chain is picked**: the button sits in the center and wears the accent. The saved list is narrow. The steps show their numbers.
- **A missing log file says so in plain words**: the Logs and files section shows "No log file yet" when no log exists. It no longer offers a button that can do nothing.

## [0.20.0] - 2026-12-09

- **Resize, shrink, and trim can run one sample file first**: drop two or more files and pick one of these actions. The first file runs alone. The menu shows the result: the picture itself for an image, the facts for a video. Each side shows the size before and after.
- **You choose after the sample**: Run the rest runs the other files with the same settings. Stop here keeps the sample output and ends the run. The done note says the rest did not run. A run of one file never shows the sample step.

- **The tile and the popup take separate themes**: pick one theme for the drop tile. Pick another theme for the windows and menus. One pick does not change the other.
- **The tile starts on graphite**: a tile with no theme pick of its own wears graphite. Pick any other theme for the tile in the Settings window. The popup keeps the theme it had.
- **The accent can match Windows or use a custom color**: Match Windows leaves each theme its own accent. A custom color is the accent on every surface, tile and windows alike.
- **The Appearance section shows a live preview**: two squares show the tile at rest and ready for a drop. The squares follow each pick in the section as you make it.

- **The drop box has three new designs**: Tile, Edge Tab, and Minimal take the place of the four old styles. A style you saved before loads as its nearest design. No action is needed. The dashed border is gone. Every design has a solid border.
- **The Tile is solid graphite**: the tile rests with a graphite face and a near-white icon. It takes color only when a drop is ready. Color now means ready.
- **The Edge Tab docks to a screen edge**: pick a side in the settings. Drag the tab along its edge to move it. Drag it to a new edge to dock it there. It never floats free.
- **Minimal is a small square with the icon only**: it rests at a small size. It opens to the full tile size while files drag over it. It folds back after the drop.
- **A setting hides the tile label**: turn off Show the Drop here label in the Settings window. The tile then shows the icon only. Minimal never shows the label.
- **Setup lives in a Settings window**: theme, style, opacity, language, the shortcut links, the hotkey, FFmpeg, and the AI tools are set in one window. The tile menu no longer holds setup. Hover a theme or a style in the window. The box shows the look at once, as the menu did. Close the window with no pick and the box goes back to the picked look.
- **Chains, watches, and history share one Manage window**: pick a page on the left. The editor opens on the right. A page that is done steps back to the window. It does not close to the desktop. The tray watch entry opens the window at the watches page. The picker footer opens it too.
- **The tile menu keeps work only**: Lock position, Choose files, and Paste stay on the tile. Manage and Settings open their windows from the same menu. Exit stays.

- **The drop popup opens as a compact action picker**: the first screen shows a short list. Your pinned favorites come first. Suggested actions for the dropped files come next. The rest sit under All actions, one click away. The full list still searches as before.
- **The search box has a label**: the box says Search actions…. The label stays in view while you type. The box no longer reads as blank.
- **A bottom line says what the marked action will do**: mark an action and the line speaks first. It can say the result goes to the clipboard. It can say a copy is made beside the original. It can say how many files a rename will touch.
- **Actions that change the original files ask first**: a rename, and any action that can write to the original files, shows a review step. The step lists the files. Run starts the work. Cancel goes back to the picker. All other actions still run with one click.
- **Chains appear in the Send To menu**: each saved chain gets one link in the Explorer Send To folder. The link name is CtxDrop plus the chain name. Pick the link and the chain runs on the files you picked. The links stay in step with your chains. A renamed or deleted chain loses its link. The plain CtxDrop link does not change.
- **A watch rule can run a chain**: the watch action list holds chains too. Pick a chain as the rule action. The chain runs with the presets in its steps.
- **A watch rule can match files by type or name**: give a rule a match list. An item is a file type, like .png, or a name pattern, like IMG_*. The watch takes only files that match. An empty list takes all files, as before.
- **The watch editor shows a preview**: press Preview in the watch editor. The list shows each file in the folder. It shows if the rule takes the file. It shows why the rule skips a file. For a taken file, it shows the output folder.

- **A watch never picks up its own outputs**: a watch run now writes its outputs to a CtxDrop output subfolder inside the watched folder. The watch sees top-level files only. An output in the subfolder never starts a new run. The watch also skips any path from that subfolder, as a second guard.
- **A resumed run uses the exact files it started with**: a run saved for resume now keeps the expanded file list from the drop. A dropped folder is not opened again at resume time. New files in the folder do not join the resumed run. Files gone since the drop are still reported and skipped, as before.
- **Themes and box styles preview as you hover**: hold the mouse over a theme or a drop box style in the menu. The box takes the look at once. Move away and close the menu, and the box goes back to the picked look. A click still picks the look for good.

## [0.19.0] - 2026-12-09

- **Extract frames can take every frame**: the action gains an Every frame mode and a JPG choice. The mode writes each frame of the first real video track in order. It makes no rate conversion. Cover art is not a track. The set-rate mode stays as it was.
- **Video join works again**: the join read the probe data from the wrong stream. The probe data never arrived. The join failed on every file. The fix reads the right stream.
- **A new action shrinks a video to a set size**: pick the size limit in MB. The action plans the bitrate from the clip length. It runs a two-pass encode. It writes an MP4 copy under the limit. Sound keeps a set share of the size. A clip that cannot fit at a watchable quality is skipped with a plain reason.
- **An audiobook splits into its chapters**: drop one audio file. The new Split into chapters action writes one file per chapter into a folder. Each file name has the chapter number and the chapter title. A file with no chapters is skipped with a plain reason.
- **Audio files merge into one audiobook**: drop two or more audio files. The new Merge into audiobook action writes one M4B file. Each input file becomes one chapter. The chapter title is the file name. A file with no readable length stops the run before work starts.
- **Convert an ebook**: a new action takes EPUB, MOBI, AZW3, and FB2 files. It writes EPUB, MOBI, AZW3, PDF, or plain text. You pick the format. The action needs Calibre.
- **Take the cover out of a book**: a new action writes the cover image of an EPUB beside the book. The action needs no extra tool.
- **Set a book title and author**: a new action writes a copy with the new title and author. The first file does not change. The action needs Calibre.
- **The done notice has an Open outputs button**: a run that ends done and leaves files on disk gets an Open outputs button next to Undo and Close. One file opens its folder with the file selected. Many files, or a folder, open the folder. The notice stays open while the button is on offer. A run that leaves one file gets a split button. The arrow section opens a menu with an Open With item. The item opens the Windows Open With dialog for that file.
- **The Open menu takes pinned programs**: pin a program in the Open button menu. A click on the pin opens the run files in that program. The menu can hold eight pins. A pin for a program that is gone drops off the list on its own.
- **A new action edits audio tags**: set the title, artist, album, year, track, and genre of many files in one drop. The action can clear the old tags first. It copies the sound. It makes no new encode. The input files stay as they are.
- **Audio can fade in and out**: set each fade length in seconds. The fade out ends at the end of the clip. A fade longer than the clip stops at the clip length. Two zero lengths skip the run.
- **Audio can lose its silence**: cut the silence at the start and the end. Or cut silence through the whole file. Set the level that counts as silence.
- **Audio can lose its noise**: the action cuts steady background noise. Set the strength. A high strength can dull the sound.
- **A new action splits a long audio file into parts**: pick a part length in minutes. Or pick At silence. The action cuts in the quiet spots. The parts land in a folder, in order. MP3, OGG, FLAC, M4A, and M4B parts split with no re-encode.
- **Print files**: a new Print action sends a document, image, or text file to the default printer. Set the copy count before the run if you need more than one copy. One file prints on its own. A bulk drop prints each file in drop order.
- **A new action splits audio by its cue sheet**: drop an audio file with its .cue file beside it. The action cuts one file per track into a folder. It uses the track titles as file names. Common formats are cut with no re-encode.
- **Make a playlist from dropped media**: drop audio or video files. The action writes one .m3u8 file. The file lists the files in drop order. Files in one folder get names only. Files across folders get full paths.
- **Copy the files a playlist names**: drop an .m3u or .m3u8 file. The action copies each named file into one folder. A missing file is named in the result. A web link is skipped. The action never loads a web link.
- **Disc images open as archives**: an ISO file now uses the 7-Zip extract action. The files land in a new folder. The extract keeps the same safety rules as other archives.
- **A new action checks files against a checksum file**: drop a .sha256, .sha512, or .md5 file. The action hashes each file the checksum file names. The result names each file as OK, FAILED, or MISSING.
- **Comic files give up their pages**: drop a .cbz file. Pick Extract comic pages. The app writes the page images to a new folder. Pages keep name order. Page 10 comes after page 9. Files that are not images stay in the archive. The result counts them.
- **Images can form a comic file**: drop image files. Pick Make comic. The app writes one .cbz file. Each image is one page. Pages keep drop order.
- **Subtitles convert between formats**: drop an SRT, WebVTT or ASS file. Pick the target format. The copy keeps the text and the timing.
- **Subtitle timing can shift**: set an offset in seconds. Each cue moves by that offset. A cue that ends at or before zero drops out. SRT and WebVTT only.
- **A video gives up its subtitle tracks**: each track becomes its own file in a folder. A bitmap track has no file form. The run names it and skips it.
- **A video gains a subtitle track**: drop one video file and one subtitle file. The copy is an MP4. The subtitle track stays selectable. The picture and the sound do not re-encode.
- **Rename files with find and replace**: type the text to find and the text to use instead. The action renames the file. It keeps the extension. A taken name gets a number. Undo restores the old name.
- **Read the text in a PDF**: the new OCR PDF action turns a PDF into one text file. Pages stay in order. The action needs Poppler and Tesseract.
- **Open the log from the drop box menu**: right-click the drop box. Click Open log file. The item stays grey until the log file exists.

## [0.18.0] - 2026-12-09

- **The watch takes many rules**: add one rule per folder. Each rule has its own folder, action, and preset. One rule can pause. The other rules keep watch. The tray shows how many folders are watched.
- **Old watch settings move on their own**: a config with the one old rule loads as a list with that rule. No step is needed.
- **The roadmap names the real state**: the safety foundation shipped in v0.8.0. The Next list names the work in flight.
- **A new action shrinks a picture to a set size**: pick the size limit in KB. Pick Keep format, JPEG, or WebP. The action writes a copy under the limit. It lowers the quality first. It shrinks the picture next. A picture that is already under the limit is copied as it is. A picture that cannot fit is skipped with a plain reason.
- **Action chains run several actions as one job**: save a chain in the new Chains dialog. The menu lists chains in their own group. Drop files on a chain. Each step takes the files the step before it made. A step can use a saved preset for its values. The chain makes one backup. One undo restores the files you dropped. The command line and the MCP server list chains and run a chain by name.

## [0.17.0] - 2026-12-08

- **A global hotkey shows or hides the drop box**: press Ctrl+Alt+D in any app. The box hides. Press the key again. The box comes to the front.
- **You can change the hotkey**: open the menu on the drop box. Open the Hotkey menu. Pick a chord from the list, or pick Off. The change works at once. No restart is needed.
- **A taken hotkey does no harm**: another app may own the chord. The app still starts. The hotkey stays off for that run. The Hotkey menu shows a note.
- **The app can watch a folder**: pick one folder and one action in the new Watch folder dialog. The dialog sits in the tray menu and in the drop box menu. New files in the folder run through the action on their own. Each run uses the normal run path. Each run keeps its backup and its undo.
- **The watch waits for each file**: a file runs when its size stops changing. A file that keeps changing for 30 seconds is skipped. Files the action does not take are skipped. One bad file never stops the watch.
- **The watch shows its state**: the dialog and the tray show on, off, folder missing, or stopped. A missing folder pauses the watch. The watch starts again when the folder returns. Files already in the folder are checked only when you turn the watch on.
- **The done notice has an Undo button**: a run that saved a backup gets an Undo button next to the done text. One click asks first. The confirm names the action and the file counts. Undo puts the original files back. It removes the files the run made. The notice then shows what the undo did. A run with no backup shows no button.
- **The portable build now uses the shared build tools**: one build script and one preflight serve all projects. The build fetches the shared tools from DevTools at a pinned commit. CtxDrop keeps only its own staging steps. The preflight runs in release mode before each build. A read-back check proves the built portable file.

## [0.16.0] - 2026-12-08

- **Favorites sit at the top of the menu**: right-click an action. Click Add to favorites. The action gets a row in the new Favorites group at the top. The group keeps your pin order. Right-click again to remove it. The old Pin name is gone. The saved pins stay.
- **Recent actions sit under Favorites**: the menu shows the last five actions you ran. A run from the menu, the command line, or an AI tool all count. The newest run sits first. A repeat run moves the action to the front.

## [0.15.0] - 2026-12-08

- **Always on top is in the main menu**: the item sits at the top level of the drop box menu. It was in the Window submenu before. The item keeps its check mark. The choice is saved. The change takes effect at once.
- **The drop box has four looks**: Classic, Rounded, Pill, and Ghost. Pick one in the new Drop box style menu. The looks change the shape of the box, not just the color. Ghost has no border. Ghost rests at 70 % opacity. It turns solid when files drag over it or when it has the keyboard focus.
- **You can resize the drop box**: unlock the position first. Drag an edge or a corner of the box. The box keeps its new size at the next start. The lock blocks the resize.

## [0.14.0] - 2026-12-08

- **All screens now use the chosen language**: the resume prompt and the preset row in the options window showed English text in every language. They now use the language you pick.
- **Screen readers name the option fields**: each field in the options window now carries its label as its accessible name.
- **The progress bar can no longer jump back**: progress reports from two threads could arrive out of order. The reports now stay in order.
- **A clearer command-line error**: `run` with `--set` or `--out-dir` and no value said "unknown option". The message now names the option and what it needs.
- **The drop target works from the keyboard**: click the drop target, or start the app. Press Enter or the Menu key. The right-click menu opens. Each menu item has a key letter. The Choose files item opens the same file picker as the tray menu.
- **Buttons take the Tab key**: the buttons in the menu window and the options window are in the Tab order. The order follows the reading order. A button with keyboard focus shows an accent border.
- **The Backups window names its controls**: Restore, Delete, and Close have key letters. The backup list and the report have names for screen readers. The Tab order is list, Restore, Delete, Close, report.

## [0.13.0] - 2026-12-08

- **Large batches**: the run shows progress for each file. The run shows the name of the file in work. A stopped run is saved. At the next start, the app offers resume or discard.
- **Presets**: the options window can save, load, and delete named presets. A preset holds the settings for one action. You can drag files onto an action row. The action runs on those files.
- **Tray mode**: a tray mode can replace the floating drop target. Set it in the Window menu. The tray icon menu holds Choose files, Show drop target, and Exit.
- **HEIC/AVIF photo details**: the app can carry HEIC and AVIF photo details into JPEG and TIFF results. The app reads the details with ffprobe. The FFmpeg setup now installs `ffprobe.exe` with `ffmpeg.exe`. GPS data, serial numbers, and maker notes stay out.

## [0.12.0] - 2026-12-08

- **Join video files**: drop two or more video files. The tool makes one MP4. The files can have mixed sizes and mixed formats. The first file sets the picture size. A file with no sound gets a silent track. The tool reads each file with ffprobe first. A file that is not a video stops the run. The message names the file.

## [0.11.0] - 2026-12-08

- **Four new tools**: **Normalize loudness** for video files. The tool uses the same target as the audio tool. **Join audio files** makes one MP3 from two or more audio files. The files can have mixed formats. **Add watermark** writes your text in the bottom-right corner of an image. **Extract pages** makes a new PDF from a page range. This tool needs Ghostscript.
- **A new parameter kind**: an action can now ask for free text. The watermark text uses this kind. The settings window shows a text box. The check for text allows at most 200 characters.

## [0.10.0] - 2026-12-08

- **Undo has a screen now**: the menu has a **Backups** button. The button opens a list of all backup batches. The list shows the date, the action, and the size of each batch. Select a batch and click **Restore** to undo the run. Click **Delete** to remove a batch.
- **AI tools can undo**: the MCP server has three new tools. `ctxdrop_list_backups` lists the batches. `ctxdrop_undo_backup` undoes one batch. `ctxdrop_delete_backup` deletes one batch.
- **Media files get a full check**: the check now decodes the full stream of a media file up to 256 MB. A damaged stream fails the check. A larger file gets the stream check only.

## [0.9.0] - 2026-12-08

- **Progress always moves**: every run shows progress. The bar moves while the work runs. The bar shows done only when the work is done. This also works for tools that cannot report progress.
- **Cancel always works**: press Esc, click Cancel, or press Ctrl+C. The run stops. The run writes no output files. The run leaves no partial files.
- **Every tool passes a torture test**: the tests use corrupt files, very large files, a missing tool, a canceled run, and a blocked output path. The original file stays safe in each test. Each failure gives a short, clear message. The tests also check all defaults. Every setting has a correct default value. Every built-in tool runs with no choices from the user.

## [0.8.0] - 2026-12-08

- **Undo for every run**: every run that creates files now records a batch in a backup folder the user manages — a plain folder, listed by `CtxDrop.exe backups`, not a hidden store. `CtxDrop.exe undo` restores backed-up originals and removes what the run made; a file the user edited after the run is left in place and the report says so. Actions that hand a file to an outside program (custom actions) get a copy of the original taken before the run, so even those runs can be undone. Old batches clean up on their own (30 days, 2 GB, oldest first; both are settings). See docs/BACKUPS.md.
- **Checks before and after every run**: before an action touches a file, the run confirms the files are still there and readable, the action's selection rule holds, the tool it needs is installed, and the output drive has room — a failed check stops the run with the reason and nothing is touched. After the run, every output is proven before it counts as done (it must exist, not be empty, and pass its format's check — a PDF must read as a PDF, an archive must open, a media file must have a stream). A result that fails is set aside in the batch's `quarantine` folder instead of being delivered, and the original stays untouched.
- **Depth for the major types**: audio gains **Change volume** (half, quieter, louder, double); video gains **Change speed** (0.5×–2×, pitch preserved, re-encoded to MP4); images gain **Convert to AVIF** with a quality choice; PDFs gain three Poppler actions — **Merge PDFs** (two or more, in drop order), **PDF to images** (150 or 300 dpi, into a folder) and **Split PDF into pages** (one file per page, into a folder). The Poppler actions use the tools that ship beside pdftotext (pdfunite, pdftoppm, pdfseparate); Poppler stays locate-only, and running one without it explains the install.

## [0.7.0] - 2026-12-08

- **Photo details in more formats**: date taken, camera and lens, and exposure now also survive into PNG results (in an `eXIf` chunk) and WebP results (in an EXIF chunk), not just JPG and TIFF. They are also read from HEIC, HEIF and AVIF photos, whose EXIF sits in the file container rather than in the decoded picture. As before, GPS location, maker notes and serial numbers are never copied, and **Strip metadata** still removes everything.
- **Portable is now a PortableApps package**: the portable download is `CtxDropPortable_<version>.paf.exe`, a real PortableApps.com installer, instead of the zip and 7z archives. It unpacks CtxDrop into a folder you pick; settings, the log and downloaded tools live in the package's `Data` folder, which upgrades keep. The installer and launcher carry CtxDrop's own icon and a custom banner. The Setup installer and the `.mcpb` bundle are unchanged.
- **Large text files**: the line-based text actions - line endings, Convert to UTF-8, the line operations (sort, reverse, shuffle, trim, remove blank/duplicate lines, number) and Counts - now stream files instead of loading them whole, so they work on files up to 1 TB instead of stopping at 64 MB. Sorting spills to disk in sorted runs; nothing in these actions holds the whole file in memory. Actions that need the whole text (JSON, CSV, case changes, extract, codecs) still stop at 64 MB with a clear message.
- **Big photos in batches**: **Images to PDF** writes each page as it goes, so a batch holds one photo at a time instead of every page. **Combine images** reads each photo's size from its header, plans the sheet, then loads each photo already shrunk to the space it fills - photos FFmpeg decodes (HEIC, AVIF, WebP) are decoded at that smaller size. Output size and quality are unchanged.

## [0.6.0] - 2026-12-07

- **Optional-tool actions**: thirteen new actions backed by tools CtxDrop locates but never downloads - SVG to PNG (ImageMagick), Compress to 7Z and Extract with 7-Zip, Markdown/DOCX/HTML conversions (Pandoc), OCR to text (Tesseract), Strip all metadata (ExifTool), PDF to text (Poppler), EPUB/MOBI conversion (Calibre) and Compress PDF (Ghostscript). They live in an "optional" pack (disable it in `config.json` like any pack); running one without its tool explains how to install it. `CtxDrop.exe deps` shows each tool's status.
- **External packs**: third-party .NET assemblies in the pack folder (a `packs` folder beside `config.json`, or `"pluginDirectory"`) can now add external-CLI actions through the `ICtxDropPack` contract. Packs are validated on load - external-CLI rows only, no id collisions - and a broken pack is skipped with a diagnostic in `deps` instead of breaking the app. See `docs/PACKS.md` and `samples/SamplePack`.
- **More FFmpeg actions**: Reverse video, Reduce noise, Extract audio (AAC), Reverse audio, and Change speed for audio. The Opus actions gained a bitrate choice.

## [0.5.0] - 2026-12-07

- **Action catalog and packs (0.5.0)**: every action now has a generated declarative descriptor - pack, file types, the external tool it needs, and (for external tools) an argv template - built from the registry itself, so menu, CLI, MCP and docs can't drift. Actions are grouped into packs (media, image, docs, text, archives, core), all on by default; `enabledPacks`/`disabledPacks` in `config.json` turn a pack off. New descriptor-driven actions: **Convert to OPUS** (audio) and **Extract audio (OPUS)** (video), using the Opus codec path FFmpeg already had. `CtxDrop.exe deps` (or `--deps`) lists packs and tool status; `docs/COVERAGE.md` is generated from the catalog by `tools/CoverageGen`.
- **Low-memory mode**: `lowMemoryMode: true` in `config.json` runs one job at a time and refuses drops over the lower input limits with a clear message, instead of running out of memory mid-job.
- **Platform services**: OS-specific work (reveal in Explorer, clipboard, data folder) now sits behind an `IPlatformServices` interface with a Windows implementation - the seam a future Linux/macOS port plugs into. No behavior change.
- CI now runs on every push and pull request (build + tests + coverage, with badges in the README); added `CONTRIBUTING.md`, `CODE_OF_CONDUCT.md`, issue/PR templates, `docs/TESTING.md`, `docs/RUNTIME.md` (.NET 10 is LTS; an earlier suggestion to downgrade to .NET 8 was rejected because .NET 8 is out of support), `docs/TROUBLESHOOTING.md`, `docs/KNOWN_ISSUES.md` and `docs/ADDING-AN-ACTION.md`.

- Photos keep their details: image actions that write a JPG or TIFF (convert, resize, compress, rotate, flip, black and white, invert, trim, pad) keep the date taken, camera and lens, exposure, author, copyright and caption. Before, all of it was lost. GPS location, maker notes and serial numbers are never copied, and the rotation stays applied to the pixels. **Strip metadata** still removes everything.

- Settings changes are no longer quietly forgotten while `config.json` has an error or can't be written. The drop target says "This change isn't saved" once (it still applies until CtxDrop closes) and offers to open the file; the menu shows the reason as its warning; `CtxDrop.exe language` fails with `settings_not_saved` (exit 1) instead of reporting success.

- **Compress to .zip / .tar.gz**: a file another program locked after you opened the menu is left out and named in the result ("1 left out (in use or access denied): …") instead of failing the whole archive; it fails only when no file can be read. Files open but shared, such as a log being written, are included. Cancel now stops within a large file, and progress moves while one is added.
- Added [ROADMAP.md](ROADMAP.md).

- **Find duplicate files** is much faster on big folders: same-size files are compared by their first 64 KB, and only files whose starts match are read in full.
- Document conversions get more time for bigger files (5 minutes plus 2 per 10 MB, at most an hour). Large documents used to be stopped after 5 minutes as "LibreOffice stopped responding", because LibreOffice prints nothing while it works; the message now says it ran out of time.
- Dropping online-only cloud files (OneDrive and similar) no longer downloads them just to show the menu: their type is judged from the name, and only the action you pick downloads what it needs.
- Extracting .zip, .tar, .tar.gz and .gz keeps some of the drive free (5% of it, between 64 MB and 1 GB) and stops with a message instead of filling the disk. A .gz that unpacks to far more than its size (a "gzip bomb") used to be able to fill the drive.
- CtxDrop is no longer published to the MCP Registry: the build no longer writes `server.json`. Releases still include the `.mcpb` bundle.
- At startup, CtxDrop removes its own leftovers from a crash or forced exit once they're a day old: decoded images in `%TEMP%\CtxDrop`, LibreOffice work folders (which held a copy of the converted document) and unfinished FFmpeg downloads.
- Image actions refuse images over 100 megapixels, and results that would be larger, with a clear message. The size is read from the file's header, so a huge image is never loaded. They used to fail with "Parameter is not valid" or run out of memory.
- **Make .ico icon** shrinks the image before padding it square, so a wide panorama no longer builds a huge canvas first.
- Text actions refuse files over 64 MB up front with a clear message. A multi-gigabyte log used to fail with a .NET error or use several gigabytes of memory.
- Screen readers now read the action menu: each action's name, detail and shortcut number, and each job's status and result (they used to hear an internal class name).
- Fixed: in the dark themes, the menu item under the mouse lost its text (a white highlight behind white text).
- Video **Resize** skips a video that's already that size or smaller instead of re-encoding it under a name like `_2160p`.
- **Compare folders**: drop two folders to see which files were added, removed or changed (byte by byte, or by size and modified time for speed), with the changed lines of text files.
- **Compare documents** now also takes spreadsheets (every sheet, row by row), presentations (slide text) and PDFs (page text in reading order).
- README: comparison limits, and that the `.diff` output is meant for reading.
- CtxDrop is no longer packaged for winget; the manifests in `packaging/winget` are removed. Install it from the GitHub releases.
- Comparison report: long lines wrap between words instead of splitting a word.

## [0.4.0] - 2026-12-05

- **Compare**: select exactly two files. Images → a PNG with the first image, the differences in red with a box around them, and the second image (tolerance for small color changes); the summary goes to the clipboard. Text files → a side-by-side HTML report with changed words highlighted, or a unified `.diff`. Word/OpenDocument/RTF documents → their text is compared the same way (needs LibreOffice; formatting and images aren't compared). Pixels transparent in both images always match; files over 64 MB or 2 million lines and images over 100 megapixels are refused with a reason; Cancel stops a long comparison.
- Drop target: when snapping, it keeps a wider gap (48 px) from the taskbar so the taskbar's own tooltips (such as "Show desktop") no longer cover it; a saved spot inside that gap moves out of it at startup.

## [0.3.0] - 2026-12-05

- **Text tools**: sort and clean lines (sort A→Z/Z→A in natural order, remove duplicates, reverse, shuffle, trim, remove empty lines, number), change case (UPPER, lower, Title, Sentence, camelCase, PascalCase, snake_case, kebab-case), extract emails, links, IP addresses or numbers, strip HTML tags, and count words and lines. The original's line endings and encoding are kept.
- **File tools**: checksums (MD5, SHA-1, SHA-256, SHA-512, CRC-32), a `.sha256` checksum file, a size report (by type, largest files, folders), find duplicate files (lists them, deletes nothing), compress to .tar.gz, Base64/hex/URL encode and decode, details for programs and DLLs (version, architecture, .NET, signature present, ASLR/DEP/CFG), copy quoted paths and names.
- **Archives**: extract .tar, .tar.gz/.tgz and .gz (unsafe paths are refused, links skipped); copy a .zip's list of contents.
- **Images**: black and white, invert colors, trim plain borders, pad to square, and combine several images side by side, stacked or as a contact sheet.
- **Video and audio**: resize to 4K/1440p/1080p/720p/480p/360p (never upscales), rotate, convert audio to mono, waveform image.
- **Themes**: right-click the drop target → Theme: Same as Windows, Light, Dark, AMOLED black, Neon, Industrial, High contrast.
- **Drop target**: paste from the clipboard (copied files, or an image/text saved to Downloads first; also Ctrl+V), Window → always on top, snap to screen edges (Shift to place freely), opacity.
- **Menu**: the last action is offered first under Recent; right-click an action to pin it to the top or hide it, and to show hidden actions again.
- Choices in options dialogs are translated.
- Reliability: the FFmpeg/LibreOffice stall watchdog is a one-shot timer reset by output instead of a once-a-second poll; the menu's phase changes are checked (invalid transitions are refused and logged); a second launch no longer blocks if the running window is busy.

- **Documents**: Word, Excel, PowerPoint, OpenDocument and RTF files convert to PDF and between formats (DOCX, ODT, RTF, plain text, HTML, XLSX, ODS, CSV, PPTX, ODP); HTML converts to PDF or DOCX, CSV to XLSX or ODS. These use [LibreOffice](https://www.libreoffice.org) in the background when it's installed; CtxDrop never downloads it, and without it the actions say "needs LibreOffice" and explain how to get it.
- **Images to PDF**: one page per image; several images combine into one PDF. No extra software needed.
- **Text and data**: SRT ⇄ WebVTT subtitles, format or minify JSON, CSV ⇄ JSON, convert to UTF-8 (from UTF-16 or legacy code pages), and LF/CRLF line endings.
- Files are detected as documents (`document` kind: `word`, `sheet`, `slides`, `pdf`), including legacy .doc/.xls/.ppt and RTF.
- Command line: `CtxDrop.exe libreoffice [--json]`, exit code 4 when LibreOffice is needed, `needs_libreoffice` in action lists. MCP: `ctxdrop_libreoffice_status`.
- Releases include `CtxDrop-<version>-mcp.mcpb`, an MCP bundle for clients that install `.mcpb` files, and the build writes the MCP Registry's `server.json` for it. winget manifests are in `packaging/winget`.
- New setting `officePath` for a LibreOffice that isn't in the usual place.
- Installer: closes a running CtxDrop before upgrading or uninstalling, and the uninstaller offers to remove CtxDrop's settings and downloaded FFmpeg and removes its Send To shortcut.

## [0.2.0] - 2026-12-04

- **Installer**: `CtxDrop-v<version>-x64-Setup.exe`, built with CrimsonInstall. Per-user install with shortcuts and an uninstaller. It asks for your language and applies it to CtxDrop, and offers to download FFmpeg only when it isn't already installed (CtxDrop's own tools folder, WinGet, Chocolatey, Scoop or PATH). The release workflow builds it alongside the archives.
- **10 languages**: English, Spanish, French, German, Italian, Portuguese (Brazil), Russian, Japanese, Korean and Simplified Chinese. CtxDrop follows Windows by default; pick another from the drop target's right-click menu → Language, or with `CtxDrop.exe language <code>`.
- **AI tools**: `CtxDrop.exe mcp` is an MCP server (list actions, detect files, run an action, FFmpeg status/install) for Claude Code, Claude Desktop, Codex, Cursor and others. A command line with `--json` output and stable exit codes (`actions`, `detect`, `run`, `ffmpeg`, `language`, `guide`) covers agents that run commands. The right-click menu → AI tools copies the setup snippets. See [docs/AI.md](docs/AI.md).
- One-click **Download FFmpeg** when an action needs it (or from the drop target's right-click menu). Fetches the FFmpeg 9.1 essentials build from Gyan's GitHub releases, verifies its SHA-256 and size, and keeps only `ffmpeg.exe` in `%LocalAppData%\CtxDrop\tools`. Shows progress and can be canceled.

## [0.1.0] - 2026-12-04

First release.

- Drop files or folders on `CtxDrop.exe`, a shortcut, or **Send To** to get a menu of actions for that file type.
- Floating always-on-top drop target when started without files: drag to move, lock/unlock, position remembered, right-click for Exit and setup shortcuts.
- Video: GIF (palette-optimized), MP4, WebM, compress, remux, extract audio, mute, trim, frames.
- Images: convert (PNG/JPG/WebP/ICO), resize, compress, lossless metadata stripping, rotate/flip, thumbnails; animated GIF to MP4.
- Audio: convert, loudness normalization, trim.
- Files: SHA-256, zip, extract zip, copy path, show in Explorer; user-defined commands in `config.json`.
- Never overwrites files; failed or canceled jobs leave nothing behind.
