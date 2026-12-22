# CtxDrop for AI agents

CtxDrop converts and processes files on a Windows PC. It makes GIF, MP4 and WebM files from video, gets and converts audio, converts, resizes and compresses images, removes image metadata, and makes `.ico` icons, SHA-256 hashes and zip files, and extracts zip files. You can use all of the actions in the drag-and-drop menu without the window, in two ways:

- **MCP server**: `CtxDrop.exe mcp` uses the Model Context Protocol over stdio. Use it from Claude Code, Claude Desktop, Codex, Cursor, VS Code or any other MCP client.
- **Command line**: `CtxDrop.exe <command> --json` writes one JSON object. Use it from an agent that can run shell commands.

To show this guide, run `CtxDrop.exe guide`.

## Where CtxDrop is

The current Windows MSI installs for the current user at `%LOCALAPPDATA%\CtxDrop-Installed\CtxDrop.exe`. If you extracted the standalone archive or installed the PortableApps package, use the executable from that copy instead. The earlier EXE installer used different paths; do not point a client at an old copy after migration.

## Connect an MCP client

Open the copy of CtxDrop you want to use. In **Settings → AI tools**, choose **Copy Codex config** for Codex or the matching copy button for another client. These buttons use the running executable's path, including when you use a portable copy.

The examples below use the current MSI path. Replace `you` with your Windows account folder name, or use the actual path to your portable copy. In JSON on Windows, write each backslash twice.

**Claude Code**

```powershell
claude mcp add ctxdrop -- "$env:LOCALAPPDATA\CtxDrop-Installed\CtxDrop.exe" mcp
```

**Claude Desktop** (`%AppData%\Claude\claude_desktop_config.json`), **Cursor** (`.cursor/mcp.json`) and other clients that use the `mcpServers` format:

```json
{
  "mcpServers": {
    "ctxdrop": {
      "command": "C:\\Users\\you\\AppData\\Local\\CtxDrop-Installed\\CtxDrop.exe",
      "args": ["mcp"]
    }
  }
}
```

**VS Code** (`.vscode/mcp.json`): put the same entry under `"servers"`, with `"type": "stdio"`.

**Codex** (`%UserProfile%\.codex\config.toml`):

```toml
[mcp_servers.ctxdrop]
command = 'C:\Users\you\AppData\Local\CtxDrop-Installed\CtxDrop.exe'
args = ["mcp"]
```

**ChatGPT**: ChatGPT connectors connect only to remote (HTTP) MCP servers. The CtxDrop server is local (stdio), so ChatGPT cannot use it directly. Use Codex, or a ChatGPT setup that can run local commands, with the command line below.

## MCP tools

| Tool | What it does |
|---|---|
| `ctxdrop_list_actions` | Lists the action ids with their parameters (`type`, `default`, `min`/`max`). It also tells you if an action needs FFmpeg or LibreOffice. Give `paths` to list only the actions that can use those files. |
| `ctxdrop_detect_files` | Gives the kind and format of each file. CtxDrop finds them from the file content (magic bytes). It also examines the files in folders. |
| `ctxdrop_plan_action` | Dry run of the same request: accepted and skipped inputs, output examples, and likely name conflicts. Does not run an action. |
| `ctxdrop_run_action` | Runs `action` on `paths`, with optional `params`, `output_dir`, and `include_output_manifest`. Gives each file that it made in `outputs`. |
| `ctxdrop_extract_context` | Reads each file in `paths` and makes a context object (schema `ctxdrop.context/1`, refer to the next section). It does not change files. It also examines the files in folders. `problems` lists the files that it cannot read. |
| `ctxdrop_list_chains` | Lists the saved action chains with their steps (action id, title, preset). |
| `ctxdrop_run_chain` | Runs the saved chain `name` on `paths`. The steps run in sequence as one job with one undo backup, and the outputs of each step go to the next step. **Ask the user first.** |
| `ctxdrop_ffmpeg_status` | Tells you if FFmpeg is available. |
| `ctxdrop_libreoffice_status` | Tells you if LibreOffice is installed and how the user can install it. Document conversions need LibreOffice. CtxDrop never installs it. |
| `ctxdrop_install_ffmpeg` | Downloads the known FFmpeg build (~114 MB), compares its SHA-256 value with the expected value and installs it. **Ask the user first.** |

### Discover direct conversions

Run `CtxDrop.exe actions --json <file>` or call `ctxdrop_list_actions` with `paths`.
The additive `conversion_discovery` field lists vetted directed routes:
CSV to TSV, TSV to CSV, TXT to Markdown, HTML or PDF, YAML to JSON,
JSON to TOML, and YAML to TOML via JSON. The existing
`actions` list is unchanged and still includes other converters.

Each inspected file has a declared format and separate evidence. Only validated
inputs get available routes. Files above the discovery limit (64 KiB each,
128 files and 2 MiB total) remain unverified, not reported as invalid.
PDF requires the stock Windows Courier New font and can reject unsupported
glyphs at run time. Each route includes its action ID, fidelity and limitations.
Review rendered conversions before choosing them.

Use the exact action ID with `plan` / `ctxdrop_plan_action`, then choose whether
to run it with `run` / `ctxdrop_run_action`. Listing and planning create no output
or configuration and do not reserve names or execute an action. This slice has no
automatic pivots, and the original handlers recheck input and environment.

For YAML to TOML, choose `text.yaml.toml.via-json`. The list names its two
steps; only that explicit action can run them. It accepts one JSON-compatible
YAML mapping, at most 64 KiB, and keeps the intermediate JSON in memory
(up to 1 MiB accepted). It writes only the final TOML file. Comments and
formatting are not kept, and TOML readers use ordinary float precision.
Aliases, tags, duplicate keys, nulls and unsupported numbers are refused.
Other pairs do not use an automatic or external fallback.

The Windows CLI keeps the existing console output encoding. If a path has
non-ASCII text, configure a UTF-8 console or use MCP, whose wire uses UTF-8.

All paths must be absolute. Each result is JSON, in `structuredContent` and in a text block. When a tool fails, it sets `isError` and gives `error.code` and `error.message`.

### Context objects (`ctxdrop.context/1`)

`ctxdrop_extract_context` and the actions `file.context.json` / `file.context.md` divide a file into parts that you can cite:

```json
{
  "schema": "ctxdrop.context/1",
  "file": { "id": "sha256:…", "name": "plan.docx", "format": "word", "kind": "document", "size": 5123 },
  "extractor": "docx",
  "tier": "text",
  "truncated": false,
  "notes": [],
  "chunks": [
    { "id": "c1", "type": "heading", "level": 1, "text": "Release plan", "loc": { "paragraph": 1 } },
    { "id": "c4", "type": "table", "text": "Owner | Date", "loc": { "table": 1, "row": 1 } }
  ]
}
```

- **Chunk types**: `heading` (with `level`), `paragraph`, `list`, `table`, `code`, `notes` (speaker notes), `comment` ("Author: text", Word and OpenDocument), `change` (a tracked change in Word or an OpenDocument text file, for example `Ana inserted: "January"`), `details` (the size and photo details of an image; the length, streams and tags of an audio or video file), `entry` (a file in an archive), `chapter` (a chapter of an audio or video file), `cue` (a subtitle cue).
- **Locations** (`loc`): `line_start`/`line_end` (text, code, Markdown), `paragraph` (Word, OpenDocument text), `table` + `row` (the tables in these files), `row_start`/`row_end` (CSV data rows; the count does not include the header), `page` (PDF), `slide` (+ `row` for a table on a slide), `sheet` + `range` (Excel and OpenDocument sheets, for example `"Totals"` and `"B1:D50"`), `box` (`{x, y, w, h}` in pixels, for text from an image), `path` (archive entries), `time_start`/`time_end` (seconds, for chapters and subtitle cues), `track` (the subtitle track of a video, from 1). A chunk that has no location (image and media details) applies to the full file.
- **Extractors**: `text`, `code`, `markdown`, `csv`, `docx`, `pptx`, `xlsx`, `odt`, `ods`, `odp`, `pdf`, `image`, `zip`, `archive` (7z, RAR, TAR and compressed TAR, read with SharpCompress), `subtitles` (`.srt` and `.vtt` files), `media` (audio and video; this needs FFmpeg with ffprobe). CtxDrop lists the entries of an archive. It does not open them. PDF needs Poppler (`pdftotext`). CtxDrop removes header and footer lines that repeat, and `notes` names the pages that have no text layer. Excel values are as stored: a date is a number of days, and `notes` tells you this. OpenDocument sheets give the text as it shows. Word text includes tracked insertions and does not include tracked deletions. For audio and video, CtxDrop reads the text subtitle tracks (a maximum of 20) and names the picture subtitle tracks in `notes`. Media details include only the tags that describe the work (for example title, artist, album and date), never location or device tags. There is no transcript of speech.
- **Tiers**: when Tesseract reads text from pixels, the chunk has `"tier": "ocr"`. The `tier` of the object is `text`, `ocr` or `text+ocr`. For a PDF, CtxDrop uses OCR only on pages that have no text layer (a maximum of 100 pages, at 300 dpi). It does this only when Poppler (`pdftoppm`) and Tesseract are both installed. If one of them is not installed, `notes` names the pages. OCR uses the English model (`eng`). Image details never include the GPS location or serial numbers. The maximum is 20,000 chunks. `truncated` tells you when CtxDrop cut the list.
- The same file always gives the same object. Use the `loc` values to cite your answer ("paragraph 12", "lines 30–41").

**Before you share:** Context exports can include private text. A PDF can contain filled answers in its page text or images. Extracting context does not remove them. Use **List PDF form fields** if you need field names and types without answers or page text. Review even that list before sharing it: a field name can contain private information.

## Command line

```text
CtxDrop.exe actions [--json] [files…]
CtxDrop.exe detect  [--json] <files…>
CtxDrop.exe plan <action-id> [--set key=value] [--out-dir DIR] [--json] <files>
CtxDrop.exe run <action-id> [--set key=value]… [--out-dir DIR] [--json [--output-manifest]] <files…>
CtxDrop.exe chains [--json]
CtxDrop.exe run-chain <name> [--out-dir DIR] [--json] <files…>
CtxDrop.exe ffmpeg [status|install] [--json]
CtxDrop.exe libreoffice [--json]
CtxDrop.exe language [auto|<code>] [--json]
CtxDrop.exe version | help | guide | mcp
```

Use `plan` before `run` with the same paths, options, and destination:

```powershell
& $exe plan text.txt.html --out-dir "C:\out" --json "C:\work\sample.txt" | Out-String
```

MCP: call `ctxdrop_plan_action` with `action`, `paths`, and optional `params` and `output_dir`.

For TXT to Markdown, RTF, Word, HTML or PDF, use `--skip-existing` with
both `plan` and `run`, or pass `"skip_existing": true` to the respective MCP tools.
The plan marks occupied names `would_skip_existing`; the run returns `skipped`
with no output for those inputs. A file, directory, or active reservation can
occupy a name. With a shared output directory, inputs are processed in order;
later inputs can still succeed if an earlier conversion failed. No fallback
directory is used. A name taken before the final move is never overwritten.
Skip-existing runs do not enter resumable History; completed outputs still
support Undo. Other actions reject this option. Keep-both remains the default.

The `ctxdrop.plan/1` result lists accepted input groups, skipped files (`not_applicable`), and path problems.
`truncated: true` means the scan stopped at its file limit. `discovered_count` counts only files seen, not all files in the folder.
Output names are examples, not reservations. Some actions and batches cannot estimate a name.
Keep Both preserves existing files, but permission checks, fallback destinations, and final names are determined when the action runs.
The plan may contain private paths and ordinary option values. Review it before sharing.

For a log or another text file, use `text.filterlines` to copy matching lines.
For example: `CtxDrop.exe run text.filterlines --set find=warning --set filtermode=keep --json "C:\Logs\app.log"`.
Use `filtermode=remove` to remove matches or `matchcase=true` to match case. This is a literal text search.
If no lines change or none remain, the action saves no file. The input does not change.


For a list of fields in an interactive PDF, run
`CtxDrop.exe run doc.pdf.formfields --json "C:\Forms\sample.pdf"`.
The file contains field names and types. Page numbers appear when the PDF
provides them. This action does not save the answers or run PDF actions.
It does not read scanned forms or XFA forms.

Exit codes: `0` ok, `1` a job failed, `2` usage error (unknown action, bad parameter), `3` FFmpeg is necessary, `4` LibreOffice is necessary.

CtxDrop is a Windows GUI program. PowerShell does not wait for it unless you capture its output. Send the output to `Out-String`: `& $exe run … --json | Out-String`. Bash (Git Bash, WSL interop), Python `subprocess` and Node `child_process` wait as usual.

### Examples

```powershell
$exe = "$env:LOCALAPPDATA\CtxDrop-Installed\CtxDrop.exe"
& $exe actions --json "C:\clips\demo.mp4" | Out-String
& $exe run video.gif --set fps=12 --set width=360 --json "C:\clips\demo.mp4" | Out-String
& $exe run image.fit1280 --out-dir "C:\out" --json "C:\photos" | Out-String
& $exe run file.hash --json "C:\iso\a.iso" | Out-String     # hash is in results[].text
```

This is an example of a `run` result:

```json
{"ok":true,"action":"video.gif","params":{"fps":"12","width":"360","start":"0","length":""},
 "results":[{"inputs":["C:\\clips\\demo.mp4"],"status":"done","outputs":["C:\\clips\\demo.gif"],"message":null,"text":null}],
 "outputs":["C:\\clips\\demo.gif"],"not_applicable":[],"problems":[],"truncated":false}
```

`status` is one of these values: `done`, `skipped` (there was nothing to do, for example compression did not make the file smaller), `failed` or `canceled`.

### Optional measured output manifest

Use `run --json --output-manifest`, or set the MCP `ctxdrop_run_action` argument
`include_output_manifest` to true. The response adds `output_manifest`
(`ctxdrop.output-manifest/1`). It uses the SHA-256 and byte count measured
for the current run's successful file outputs by the existing undo pipeline.
Each row points to `results[result_index].outputs[output_index]` (zero-based)
instead of disclosing another copy of a filename or full path.

A row can be `measured`, `unavailable` (no usable measurement), or
`folder_not_hashed`. Only measured rows have `bytes` and `sha256`. Failed,
skipped, and canceled jobs do not add receipt rows. The manifest does not
write a separate file or re-open a saved journal. It reports bytes observed
when undo recorded the path after publication. It does not guard against a
concurrent replacement around that measurement. Normal action results remain unchanged.
For a separate checksum file for files you select, use `file.manifest`.

## Behavior that you can trust

- **CtxDrop never writes over a file.** If `demo.gif` exists, the output is `demo_2.gif`. Read the real names in `outputs`.
- **Atomic per output.** CtxDrop stages and verifies ordinary generated outputs before publishing each one without replacing an existing file. A later publication can fail after an earlier output was created. Review the partial result before retrying; the job is not an all-or-nothing transaction.
- **Output location.** By default, the output goes next to each input. The `config.json` file of the user can change this. You can also use `--out-dir` or `output_dir`. If CtxDrop cannot write to the folder, the output goes to `Documents\CtxDrop Output`, and `message` tells you.
- **Folders.** CtxDrop uses the files in folders and in all their subfolders. It does not use hidden files, system files or links. The maximum is `maxFolderFiles` files (default 2000).
- **One job for each file, or one job for all files.** Most actions run one time for each file. `file.zip`, `file.targz`, `file.hash`, `file.checksum`, `file.manifest`, `file.report`, `file.dupes`, `image.pdf`, `image.combine`, `comic.build` and the `*.compare` actions run one time for all inputs.
- **Selection rules.** `image.compare`, `text.compare` and `doc.compare` need exactly 2 files. For `doc.compare`, a minimum of one file must be a document (Word, Excel, PowerPoint, OpenDocument, RTF or PDF). `folder.compare` needs exactly 2 folders. Action lists show these rules as `selection`. With a different number of files, the action fails with code `not_applicable` (exit 2). Two identical inputs give `status: skipped`. The summary (`+X −Y lines`, or the percent of pixels that are different and the changed area) is in `message`. Limits: text up to 64 MB and 2,000,000 lines, images up to 100 megapixels. A larger input fails, and `message` tells you which file and why.
- **FFmpeg.** Video, audio, WebP and HEIC/AVIF actions need FFmpeg. `needs_ffmpeg` shows which actions need it. Without FFmpeg, these actions fail with code `ffmpeg_missing` (exit 3).
- **LibreOffice.** Document conversion actions marked `needs_libreoffice: true` need LibreOffice. The PDF form list and annotation export do not. Without it, they fail with code `libreoffice_missing` (exit 4). Tell the user to install it (`winget install TheDocumentFoundation.LibreOffice`). Do not try to download it yourself.
- **Settings.** `CtxDrop.exe language <code>` fails with code `settings_not_saved` (exit 1) when `config.json` has an error or CtxDrop cannot write to it. Tell the user to examine and correct the file. Do not change the file yourself.
- **Machine output is always English**, in all UI languages.

## Common action ids

For the full and correct list, run `actions --json`. The list includes the custom actions of the user (`custom.N`).

| Kind | Ids |
|---|---|
| Subtitle conversion and timing | The FFmpeg action `sub.convert` and chains that use it cannot run. Its ID and `subformat` options are retained. The built-in `text.vtt` (SRT to WebVTT), `text.srt` (WebVTT to SRT), and `sub.shift` actions remain available. For a selectable track in a new MP4, use `video.subs.embed` with one local MP4 up to 256 MiB and one valid UTF-8 SRT or WebVTT file up to 2 MiB. |
| Video | `video.gif`, `video.gif.small`, `video.gif.custom` (fps, width, start, length), `video.mp4`, `video.compress`, `video.fit` (maxmb), `video.webm`, `video.mkv`, `video.mp3`, `video.wav`, `video.mute`, `video.trim` (start, end, precise), `video.scale` (height), `video.rotate` (rotate: cw, ccw, 180), `video.still` (at), `video.frames` (fps, framesmode, framesformat), `video.subs.extract`, `video.subs.embed`, `sub.shift` (offset) |
| Image | `image.png`, `image.jpg`, `image.webp`, `image.half`, `image.fit1920`, `image.fit1280`, `image.fit` (maxkb, fitformat), `image.resize` (percent, maxw, maxh), `image.compress`, `image.strip`, `image.rotcw`, `image.rotccw`, `image.rot180`, `image.flip`, `image.flipv`, `image.gray`, `image.invert`, `image.trim`, `image.square`, `image.thumb`, `image.ico`, `image.pdf`, `image.combine` (layout: grid, row, column), `image.compare` (tolerance 0–255), `image.gif2mp4`, `comic.build` |
| Audio | `audio.mp3`, `audio.m4a`, `audio.wav`, `audio.flac`, `audio.ogg`, `audio.normalize`, `audio.mono`, `audio.waveform`, `audio.trim` (start, end), `audio.tags` (title, artist, album, year, track, genre, clear), `audio.fade` (fadein, fadeout), `audio.silence` (silencemode, threshold), `audio.denoise` (strength), `audio.split` (splitmode, splitminutes), `audio.cue.split`, `audiobook.chapters`, `audiobook.merge` |
| Document | `doc.pdf`, `doc.docx`, `doc.odt`, `doc.rtf`, `doc.txt`, `doc.html`, `doc.xlsx`, `doc.ods`, `doc.csv`, `doc.pptx`, `doc.odp`, `doc.compare` (format: html, diff; ignorespace), `doc.print` (copies), `doc.pdf.ocr` (lang), `doc.pdf.annotations`, `doc.pdf.formfields`, `ebook.convert` (bookformat: epub, mobi, azw3, pdf, txt), `ebook.cover`, `ebook.meta` (title, author) |
| Text | `text.csv.tsv`, `text.tsv.csv`, `text.json.yaml`, `text.yaml.json`, `text.txt.md`, `text.txt.rtf`, `text.txt.docx`, `text.txt.html`, `text.txt.pdf`, `text.vtt`, `text.srt`, `text.json.pretty`, `text.json.min`, `text.csv2json`, `text.json2csv`, `text.utf8`, `text.lf`, `text.crlf`, `text.lines` (lines: sort, sortdesc, dedupe, reverse, shuffle, trim, noblank, number), `text.case` (case: upper, lower, title, sentence, camel, pascal, snake, kebab), `text.extract` (extract: emails, urls, ips, numbers), `text.striphtml`, `text.stats`, `text.compare` (format: html, diff; ignorespace), `playlist.build`, `playlist.copy` |
| Files | `archive.extract`, `archive.extract7z`, `archive.extracttar`, `archive.list`, `comic.extract`, `file.hash`, `file.checksum` (algo: sha256, sha1, md5, sha512, crc32), `checksum.verify`, `file.manifest`, `file.zip`, `file.targz`, `file.report`, `file.dupes`, `file.encode` (codec: base64, base64-decode, hex, hex-decode, url, url-decode), `file.peinfo`, `file.rename` (find, replace), `folder.compare` (content: true/false) |

### Explicit PDF form answers

Ordinary context objects and bundles exclude PDF form dictionary metadata and answers. `doc.pdf.formfields` exports supported visible field names/types/page/required/readOnly only. The PDF-only `doc.pdf.context.formvalues` GUI/action ID explicitly includes supported visible answers in `_context_form_values.json`; hidden/password/file-upload/signature/action fields remain excluded.

CLI `context`/`bundle` callers may explicitly pass `--set pdf_form_values=true`. MCP callers may set `params.pdf_form_values` to true on `ctxdrop_extract_context` or `ctxdrop_bundle_context`. The option defaults to false and is never enabled by ordinary GUI context/bundle creation. Page-visible text remains ordinary page content; this boundary does not redact printed answers. Inventory names are bounded to 1 Mi UTF-16 characters in aggregate and 8 MiB encoded JSON; explicit values have a 4 Mi character aggregate guard. PDF parsing is in-process and is not a hostile-input sandbox.
The additional direct routes are `text.csv.xlsx`, `doc.xlsx.csv.native`, `text.xml.json`, `text.jsonl.csv`, `text.tsv.json`, `text.csv.sqlite`.

SQLite exports are available on supported Windows builds. Run `data.sqlite.tables` to get
the exact stored names first. Then call an export such as `data.sqlite.json`, optionally
setting `params.table` to that exact name (CLI: `--set table=NAME`). The defaults accept a
single stored table, not a database snapshot with a WAL. JSON, JSON Lines, and YAML are
best for numeric and null values; use Excel for literal text cells without formulas.
See [Text utilities](TEXT-UTILITIES.md#export-a-sqlite-table-or-inspect-table-names)
for the file, table, and output limits.

The built-in PDF text-layer routes are `doc.pdf.txt.native` (TXT),
`doc.pdf.html.native` (standalone HTML), and `doc.pdf.docx.native` (editable Word text).
They keep text, not images, formatting or layout. Reading order can differ. Image-only
and password-protected PDFs produce no output. These routes do not start OCR or use
Poppler, LibreOffice, or external data. The limits are 32 MiB, 200 pages, 100,000
letters per page and 4 Mi characters of extracted text.

### Folder inventory report (Windows CLI)

`CtxDrop.exe folder-inventory <directory> [--out-dir EXISTING-DIRECTORY] [--json]`
scans one explicitly selected folder on a local, fixed NTFS volume. The command
always prints JSON. If you supply `--out-dir`, it also writes a new
`FolderInventory.json` there. Choose an existing folder outside the scanned
tree. The command refuses an existing report and never modifies the source.

- Paths in the report are relative to the selected folder. Review the names
  before sharing a report. The command does not open file contents.
- Empty directories are confirmed only when enumeration finishes. A
  `likely_temporary` flag is a name hint for `.tmp`, `.temp`, or `.swp`, not
  a recommendation to delete. This command does not delete anything.
- It does not follow junctions or links or check their targets, so it cannot
  say whether a link is broken. Offline and recall-marked entries are skipped.
  Network paths, drive roots, and unsafe ancestors are refused.
- The walk stops at 2,000 entries, eight levels, or a five-second scan budget
  checked between filesystem calls. One slow operating-system call can go
  beyond the budget. `truncated`, `limits`, and `skipped` identify incomplete
  coverage. This is not a snapshot of a folder that is changing during the scan.
- This command is CLI-only. Files passed to CtxDrop are not treated as a request
  to scan their parent folder.

### Convert TAR to ZIP

Use `CtxDrop.exe run archive.tar.zip --json <input.tar>` or the same action ID
with `ctxdrop_run_action`. The Archives menu offers it for detected TAR files.
This route accepts uncompressed standard USTAR with regular files and folders
only. It writes a separate ZIP without extracting entry paths to disk. It
recompresses file data and does not copy dates, permissions, owners, or other
archive metadata. The original archive and any existing ZIP stay unchanged.

The route refuses GNU and PAX extension records, sparse or special entries,
links, ambiguous names, and incomplete archives. Limits are 128 MiB input,
120 MiB member data, 2,000 entries, and a cooperative 30-second deadline.
The option is not available for compressed TAR.

For the reverse route, see [Convert ZIP to TAR](ZIP-TO-TAR.md).

### Correct subtitle timing drift

Use the subtitle action in the Windows menu or run
`CtxDrop.exe run sub.retime --set timing_scale=102 --set timing_offset=-0.25 --json sample.srt`.
MCP uses the same ID and parameter keys. This is separate from `sub.shift`,
which moves every cue by the same amount. The existing SRT/WebVTT conversion
actions do not change.

The new time is the original time multiplied by the percent divided by 100,
then moved by the offset in seconds. In this example the cue at 60 seconds
moves to 60.950 seconds. The action writes a separate, UTF-8 SRT or WebVTT
copy with normalized line endings. It reports cues that end at or before zero
and cues whose starts are moved to zero. It does not run FFmpeg.

It accepts UTF-8 and BOM-marked UTF-16 files up to 4 MiB and 20,000 cues.
Malformed timing causes the whole file to fail without output. WebVTT
timestamp maps and inline cue timestamps require other tools. Ordinary
WebVTT cue identifiers, cue settings, NOTE, STYLE and REGION blocks stay in
the copy. This does not automatically find the correct scale or offset.

### Inspect an MSI package

Select **Inspect MSI package** in the Windows menu, or run
`CtxDrop.exe run file.msi.summary --json <package.msi>`. The MCP action uses the
same ID. It creates a separate JSON report with the MSI product code and
version, and the upgrade code and numeric language ID when present. These
values are declared by the package. They do not verify the publisher, the
signature, or a safe installation.

The action accepts explicit local NTFS .msi files up to 64 MiB each, with
paths shorter than 260 characters and up to 32 files per selection. It refuses linked paths, online-only files, MSI-shaped
files without valid product metadata, transforms, and patches, even when
renamed to .msi. It uses the
[read-only Windows Installer database mode](https://learn.microsoft.com/en-us/windows/win32/api/msiquery/nf-msiquery-msiopendatabasew)
and queries four fixed properties. It does not install anything, open
embedded files, execute package actions, or resolve network sources. The
10-second deadline is checked between database calls; an individual Windows
call can take longer. The report only goes to a checked local output folder,
and existing files are not overwritten.

### Read one Windows drive's space without scanning

Run `CtxDrop.exe drive-info C:\ --json` for a single, explicitly typed fixed local
drive root. Use the backslash and the drive letter only. This Windows-only CLI
command is not a drag-and-drop, Explorer or MCP action. It prints values to
stdout and does not read or change settings or write a file.

The JSON reports the drive letter, filesystem, capacity, total free space, and
free space available to the current caller, all sizes in bytes. Windows quotas
can affect the capacity and available numbers; they are not a measurement of
physical device size. It does not report volume labels, serial numbers, file
names, or access permissions. It does not list drives, traverse folders, mount
anything, or query network shares.

The command refuses relative paths, folders, UNC and device paths, SUBST
letters, removable/optical drives, and volume mappings it cannot confirm.
Metadata is sampled, not atomic. Disk usage can change while the command runs,
and an individual Windows metadata call is not interruptible.
### Optional restricted MCP mode

Existing `CtxDrop.exe mcp` behavior stays unchanged. To select the narrower read mode, configure the client arguments with explicit allowed folders:

```json
"args": ["mcp", "--restricted", "--allow-root", "C:\\work\\notes"]
```

Repeat `--allow-root` for up to 16 existing ordinary folders on fixed local Windows NTFS volumes. Drive roots are unsupported. With no roots, file access is denied; named JSON schemas still work. Root identities are pinned at startup. Requests and saved settings cannot change permission. Restart the server to choose different roots.

This mode exposes only `ctxdrop_extract_context`, `ctxdrop_search_context`, and `ctxdrop_context_schema`. Extraction accepts explicitly named `.txt`, `.md`, `.cs`, `.py`, `.js`, `.ts`, `.json`, `.yaml`, and `.yml` files. It does not expand folders. Each input is at most 4 MiB, with at most 16 extraction inputs per call. The parser and SHA-256 use the same guarded byte snapshot. Bundle search and schema projection read a single existing bounded bundle; stored citation paths are data and are never opened.

Other tools and auxiliary extraction options return `operation_not_allowed`. Paths outside startup roots, relative paths, traversal, UNC/device paths, alternate streams, links and offline placeholders are refused without returning the denied path. Hardlinks are refused too. The server loads no settings, external packs, custom actions, chains, optional engines or models in this mode. It starts no downloads or output writes. Two bounded workers keep the protocol reader available for cancellation; excess concurrent work is refused instead of queued.

This is an application access boundary, not an OS sandbox. It does not redact private text. Qualification covers fixed local Windows NTFS and owned fixtures; no broader filesystem, hostile concurrent rename, network-share or cloud-provider guarantee is claimed. The ordinary mode retains its current filesystem permissions and behavior.
