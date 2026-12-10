# CtxDrop for AI agents

CtxDrop converts and processes files on a Windows PC: video to GIF/MP4/WebM, audio extraction and conversion, image conversion/resizing/compression/metadata stripping, `.ico` icons, SHA-256 hashes, zip and unzip. Everything the drag-and-drop menu does is also available headlessly, two ways:

- **MCP server**: `CtxDrop.exe mcp` speaks the Model Context Protocol over stdio. Use it from Claude Code, Claude Desktop, Codex, Cursor, VS Code, or any MCP client.
- **Command line**: `CtxDrop.exe <command> --json` prints one JSON object. Use it from any agent that can run shell commands.

Print this guide with `CtxDrop.exe guide`.

## Where CtxDrop is

The installer puts it at `%LocalAppData%\Programs\CtxDrop\CtxDrop.exe` (per-user install) or `%ProgramFiles%\CtxDrop\CtxDrop.exe` (all users). The portable release is wherever the user unpacked it.

## Connect an MCP client

Replace the path with the real one. On Windows, JSON needs doubled backslashes.

**Claude Code**

```powershell
claude mcp add ctxdrop -- "$env:LOCALAPPDATA\Programs\CtxDrop\CtxDrop.exe" mcp
```

**Claude Desktop** (`%AppData%\Claude\claude_desktop_config.json`), **Cursor** (`.cursor/mcp.json`) and other clients using the `mcpServers` format:

```json
{
  "mcpServers": {
    "ctxdrop": {
      "command": "C:\\Users\\you\\AppData\\Local\\Programs\\CtxDrop\\CtxDrop.exe",
      "args": ["mcp"]
    }
  }
}
```

**VS Code** (`.vscode/mcp.json`): the same entry under `"servers"` with `"type": "stdio"`.

**Codex** (`%UserProfile%\.codex\config.toml`):

```toml
[mcp_servers.ctxdrop]
command = 'C:\Users\you\AppData\Local\Programs\CtxDrop\CtxDrop.exe'
args = ["mcp"]
```

**ChatGPT**: ChatGPT's connectors talk to remote (HTTP) MCP servers, and CtxDrop's server is local (stdio), so ChatGPT can't call it directly. Use Codex, or any ChatGPT setup that can run local commands, with the command line below.

The drop target's right-click menu has **AI tools**, which copies these snippets with the real path filled in.

## MCP tools

| Tool | What it does |
|---|---|
| `ctxdrop_list_actions` | Lists action ids with their parameters (`type`, `default`, `min`/`max`) and whether they need FFmpeg or LibreOffice. Pass `paths` to list only the actions that apply to those files. |
| `ctxdrop_detect_files` | Reports each file's kind and format, detected from content (magic bytes). Folders are expanded. |
| `ctxdrop_run_action` | Runs `action` on `paths` with optional `params` and `output_dir`. Returns every created file in `outputs`. |
| `ctxdrop_extract_context` | Reads each file in `paths` into a context object (schema `ctxdrop.context/1`, see below). Read-only; folders are expanded. Unsupported files are listed in `problems`. |
| `ctxdrop_list_chains` | Lists the saved action chains with their steps (action id, title, preset). |
| `ctxdrop_run_chain` | Runs the saved chain `name` on `paths`: its steps run in order as one job with one undo backup, each step's outputs feeding the next. **Ask the user first.** |
| `ctxdrop_ffmpeg_status` | Says whether FFmpeg is available. |
| `ctxdrop_libreoffice_status` | Says whether LibreOffice is installed (needed for document conversions) and how the user can install it. CtxDrop never installs it. |
| `ctxdrop_install_ffmpeg` | Downloads the pinned FFmpeg build (~114 MB), checks its SHA-256 and installs it. **Ask the user first.** |

Paths must be absolute. Results come back as JSON in both `structuredContent` and a text block; failures set `isError` and carry `error.code` and `error.message`.

### Context objects (`ctxdrop.context/1`)

`ctxdrop_extract_context` (and the actions `file.context.json` / `file.context.md`) turn a file into parts you can cite:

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

- **Chunk types**: `heading` (with `level`), `paragraph`, `list`, `table`, `code`, `notes` (speaker notes), `comment` ("Author: text", Word and OpenDocument), `change` (a Word tracked change, for example `Ana inserted: "January"`), `details` (an image's size and photo details), `entry` (a file in an archive).
- **Locations** (`loc`): `line_start`/`line_end` (text, code, Markdown), `paragraph` (Word, OpenDocument text), `table` + `row` (their tables), `row_start`/`row_end` (CSV data rows, header not counted), `page` (PDF), `slide` (+ `row` for a slide table), `sheet` + `range` (Excel and OpenDocument sheets, for example `"Totals"` and `"B1:D50"`), `box` (`{x, y, w, h}` in pixels, text read from an image), `path` (archive entries). A chunk with no location (image details) applies to the whole file.
- **Extractors**: `text`, `code`, `markdown`, `csv`, `docx`, `pptx`, `xlsx`, `odt`, `ods`, `odp`, `pdf`, `image`, `zip`, `archive` (7z, RAR, TAR and compressed TAR, read with SharpCompress). ZIP archives are listed, not opened. PDF needs Poppler (`pdftotext`); repeated header and footer lines are removed, and pages with no text layer are named in `notes`. Excel values are shown as stored (a date is a day count; `notes` says so); OpenDocument sheets give the text as displayed. Word text includes tracked insertions and leaves out tracked deletions.
- **Tiers**: text read from pixels by Tesseract has `"tier": "ocr"` on the chunk. The object's `tier` is `text`, `ocr` or `text+ocr`. PDFs use OCR only for pages with no text layer (at most 100 pages, rendered at 300 dpi), and only when Poppler's `pdftoppm` and Tesseract are both installed; otherwise `notes` names the pages. OCR uses the English model (`eng`). Image details never include the GPS location or serial numbers. At most 20,000 chunks; `truncated` says when the list was cut.
- The same file always gives the same object. Use the `loc` values to cite your answer ("paragraph 12", "lines 30–41").

## Command line

```text
CtxDrop.exe actions [--json] [files…]
CtxDrop.exe detect  [--json] <files…>
CtxDrop.exe run <action-id> [--set key=value]… [--out-dir DIR] [--json] <files…>
CtxDrop.exe chains [--json]
CtxDrop.exe run-chain <name> [--out-dir DIR] [--json] <files…>
CtxDrop.exe ffmpeg [status|install] [--json]
CtxDrop.exe libreoffice [--json]
CtxDrop.exe language [auto|<code>] [--json]
CtxDrop.exe version | help | guide | mcp
```

Exit codes: `0` ok, `1` a job failed, `2` usage error (unknown action, bad parameter), `3` FFmpeg needed, `4` LibreOffice needed.

CtxDrop is a Windows GUI program, so PowerShell doesn't wait for it unless its output is captured. Pipe it: `& $exe run … --json | Out-String`. Bash (Git Bash, WSL interop), Python `subprocess` and Node `child_process` wait normally.

### Examples

```powershell
$exe = "$env:LOCALAPPDATA\Programs\CtxDrop\CtxDrop.exe"
& $exe actions --json "C:\clips\demo.mp4" | Out-String
& $exe run video.gif --set fps=12 --set width=360 --json "C:\clips\demo.mp4" | Out-String
& $exe run image.fit1280 --out-dir "C:\out" --json "C:\photos" | Out-String
& $exe run file.hash --json "C:\iso\a.iso" | Out-String     # hash is in results[].text
```

A `run` result looks like this:

```json
{"ok":true,"action":"video.gif","params":{"fps":"12","width":"360","start":"0","length":""},
 "results":[{"inputs":["C:\\clips\\demo.mp4"],"status":"done","outputs":["C:\\clips\\demo.gif"],"message":null,"text":null}],
 "outputs":["C:\\clips\\demo.gif"],"not_applicable":[],"problems":[],"truncated":false}
```

`status` is one of `done`, `skipped` (nothing to do, e.g. compression wouldn't shrink the file), `failed` or `canceled`.

## Behaviour to rely on

- **Never overwrites.** An existing `demo.gif` makes the output `demo_2.gif`. Read the real names from `outputs`.
- **Atomic.** Work goes to a temp name and is renamed only on success. Failed jobs leave nothing behind.
- **Output location.** Beside each input by default (the user's `config.json` can change that), or `--out-dir` / `output_dir`. If the folder isn't writable, output goes to `Documents\CtxDrop Output` and `message` says so.
- **Folders** are expanded recursively (hidden/system files and links skipped, up to `maxFolderFiles`, default 2000).
- **Per-file vs batch.** Most actions run once per file. `file.zip`, `file.targz`, `file.hash`, `file.checksum`, `file.manifest`, `file.report`, `file.dupes`, `image.pdf`, `image.combine`, `comic.build` and the `*.compare` actions run once for all inputs.
- **Selection rules.** `image.compare`, `text.compare` and `doc.compare` need exactly 2 files (`doc.compare`: at least one a document; Word, Excel, PowerPoint, OpenDocument, RTF or PDF), and `folder.compare` needs exactly 2 folders; action lists show this as `selection`, and other counts fail with code `not_applicable` (exit 2). Identical inputs give `status: skipped`. The summary (`+X −Y lines`, or percent of pixels differing and the changed area) is in `message`. Limits: text up to 64 MB and 2,000,000 lines, images up to 100 megapixels; larger inputs fail with a `message` saying which file and why.
- **FFmpeg.** Video, audio, WebP and HEIC/AVIF actions need it; `needs_ffmpeg` says which. Without it they fail with code `ffmpeg_missing` (exit 3).
- **LibreOffice.** `doc.*` actions need it (`needs_libreoffice: true`). Without it they fail with code `libreoffice_missing` (exit 4); tell the user to install it (`winget install TheDocumentFoundation.LibreOffice`), don't try to download it yourself.
- **Settings.** `CtxDrop.exe language <code>` fails with code `settings_not_saved` (exit 1) when `config.json` has an error or can't be written; tell the user to fix or check the file, don't rewrite it yourself.
- **Machine output is English** whatever UI language the user chose.

## Common action ids

Run `actions --json` for the authoritative list, including the user's custom actions (`custom.N`).

| Kind | Ids |
|---|---|
| Video | `video.gif`, `video.gif.small`, `video.gif.custom` (fps, width, start, length), `video.mp4`, `video.compress`, `video.fit` (maxmb), `video.webm`, `video.mkv`, `video.mp3`, `video.wav`, `video.mute`, `video.trim` (start, end, precise), `video.scale` (height), `video.rotate` (rotate: cw, ccw, 180), `video.still` (at), `video.frames` (fps, framesmode, framesformat), `video.subs.extract`, `video.subs.embed`, `sub.convert` (subformat), `sub.shift` (offset) |
| Image | `image.png`, `image.jpg`, `image.webp`, `image.half`, `image.fit1920`, `image.fit1280`, `image.fit` (maxkb, fitformat), `image.resize` (percent, maxw, maxh), `image.compress`, `image.strip`, `image.rotcw`, `image.rotccw`, `image.flip`, `image.gray`, `image.invert`, `image.trim`, `image.square`, `image.thumb`, `image.ico`, `image.pdf`, `image.combine` (layout: grid, row, column), `image.compare` (tolerance 0–255), `image.gif2mp4`, `comic.build` |
| Audio | `audio.mp3`, `audio.m4a`, `audio.wav`, `audio.flac`, `audio.ogg`, `audio.normalize`, `audio.mono`, `audio.waveform`, `audio.trim` (start, end), `audio.tags` (title, artist, album, year, track, genre, clear), `audio.fade` (fadein, fadeout), `audio.silence` (silencemode, threshold), `audio.denoise` (strength), `audio.split` (splitmode, splitminutes), `audio.cue.split`, `audiobook.chapters`, `audiobook.merge` |
| Document | `doc.pdf`, `doc.docx`, `doc.odt`, `doc.rtf`, `doc.txt`, `doc.html`, `doc.xlsx`, `doc.ods`, `doc.csv`, `doc.pptx`, `doc.odp`, `doc.compare` (format: html, diff; ignorespace), `doc.print` (copies), `doc.pdf.ocr` (lang), `ebook.convert` (bookformat: epub, mobi, azw3, pdf, txt), `ebook.cover`, `ebook.meta` (title, author) |
| Text | `text.vtt`, `text.srt`, `text.json.pretty`, `text.json.min`, `text.csv2json`, `text.json2csv`, `text.utf8`, `text.lf`, `text.crlf`, `text.lines` (lines: sort, sortdesc, dedupe, reverse, shuffle, trim, noblank, number), `text.case` (case: upper, lower, title, sentence, camel, pascal, snake, kebab), `text.extract` (extract: emails, urls, ips, numbers), `text.striphtml`, `text.stats`, `text.compare` (format: html, diff; ignorespace), `playlist.build`, `playlist.copy` |
| Files | `archive.extract`, `archive.extract7z`, `archive.extracttar`, `archive.list`, `comic.extract`, `file.hash`, `file.checksum` (algo: sha256, sha1, md5, sha512, crc32), `checksum.verify`, `file.manifest`, `file.zip`, `file.targz`, `file.report`, `file.dupes`, `file.encode` (codec: base64, base64-decode, hex, hex-decode, url, url-decode), `file.peinfo`, `file.rename` (find, replace), `folder.compare` (content: true/false) |
