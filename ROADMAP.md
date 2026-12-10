# Roadmap

What's next for CtxDrop, roughly in priority order. Finished work moves to the [changelog](CHANGELOG.md).

## Next

Everything planned before has shipped. The safety foundation (pre-flight checks, verify-after-write, undo
backed by a backup store) came in v0.8.0. Multiple watch rules, action chains and shrink-to-a-set-size came in
v0.18.0. The run journal with safe resume came after v0.20.2.

A short README front page, a CI run in another time zone and language, a stable contract for AI agents, an
accessibility pass on the newer windows, splitting the two largest files, and a manual "Check for updates" are
done (see the changelog). The next pick comes from the tracks below.

## Context objects (a larger track)

Treat every dropped file as a **structured context object**, not a blob of text: its parts, each with a
citation back to where it came from. This makes every file type useful to AI tools: extract, search,
transform and verify.

**How it fits CtxDrop's rules.** CtxDrop works offline, with no cloud APIs and no telemetry
([out of scope](docs/KNOWN_ISSUES.md)). So the split is:

- **CtxDrop extracts.** Local parsers and the optional tools it already locates (Tesseract, Poppler,
  Pandoc, ExifTool, FFmpeg) produce the context object. The same input always gives the same output.
- **Your AI tool reasons.** Summaries, Q&A, action items from prose, sentiment and critique come from the
  user's own AI tool (Claude, Codex and others), which reads the object through MCP or the CLI.
- An in-app model would only ever be local, opt-in and off by default. It isn't planned.

About 20 existing actions already pull out the raw pieces: PDF text, OCR, subtitles, frames, Markdown
conversion, archive listing and photo details. This track gives them one shape, with citations.

### A. The context object (foundation): done

The schema `ctxdrop.context/1`, the actions "Extract context (JSON)" and "(Markdown)" and the MCP tool
`ctxdrop_extract_context` are in (see the changelog and [docs/AI.md](docs/AI.md)). The first extractors are
text and code (blocks with line ranges), Markdown, CSV/TSV, Word `.docx` and ZIP listings. The agent
contract test covers the tool.

Section B has started: PDFs (page text through Poppler, repeated headers and footers removed, pages with no
text layer named), PowerPoint `.pptx` (slide titles, text, table rows and speaker notes) and Excel `.xlsx`
(non-empty rows in groups of 50, cited as `Sheet!B1:D50`) are in. So are OpenDocument `.odt`, `.ods` and `.odp`
(also flat XML and templates), and Word comments and tracked changes. Images (size, safe photo details
and OCR text with pixel boxes) and OCR for PDF pages with no text layer are in too; both use Tesseract when it
is installed, and OCR chunks carry `tier: "ocr"`. Still to do in B: PDF tables and form fields, OpenDocument
tracked changes, audio and video.

### B. Extractors by file type (local and deterministic)

| Type | What it extracts |
|------|------------------|
| Documents (DOCX, ODT, RTF, HTML, MD, TXT) | Heading tree, lists, tables, comments and tracked changes, clean Markdown normalization |
| PDFs | Page-cited text in reading order, tables, form fields (AcroForm), repeated headers and footers removed; OCR only for pages with no text layer |
| Images | OCR text with positions (Tesseract), screenshot text, photo details, dimensions |
| Audio | Timestamped transcript through **whisper.cpp as an optional tool** (the pinned FFmpeg build has no speech-to-text); chapters and silence-based segments |
| Video | Scene-change key frames with timestamps (FFmpeg), subtitle tracks, transcript of the audio, OCR of on-screen text in key frames |
| Spreadsheets and data (CSV, XLSX, ODS, JSON) | Per sheet: columns, types, empty counts, ranges, outliers; Parquet needs a reader library (to decide) |
| Presentations (PPTX, ODP) | Slide by slide: title, text and speaker notes. Keynote files aren't readable without a Mac; export to PPTX first |
| Code and config (PY, TS, YAML, SQL, SH, …) | Language, outline (functions, classes), imports and dependencies, routes and endpoints, config keys |
| Archives (ZIP, TAR, 7Z) | Tree with sizes and hashes; inner files go through their own extractors, within the existing extraction limits |

### C. Across files

1. **Citations everywhere**: every chunk carries file id, format and location, so an answer built on it can
   point to page 4 or 12:31 in a recording.
2. **Bundles**: one context file for a whole drop, a folder or an archive, with a local full-text search
   across its chunks. CtxDrop's compare actions already align two documents; the AI tool reconciles a
   recording against a document, or a screenshot plus a log plus code.
3. **Tiers by cost**: text layers first, OCR only on pages that have none, transcripts and key-frame OCR only
   when asked. The object records which tier produced each chunk.
4. **Output schemas**: named JSON Schemas shipped with CtxDrop (Contacts, Action items, Line items, Risks).
   Parts CtxDrop can fill deterministically, it fills: emails, links, form fields, table rows. The rest goes
   to the AI tool together with the schema.

**Not in CtxDrop itself**: summaries, sentiment, narrative critique, telling speakers apart, and reading
values off charts. These need a language or vision model, so the user's AI tool does them from the context
object.

**Decisions needed before starting**: whisper.cpp as an optional tool; a Parquet reader library; a code
outliner (simple patterns, or tree-sitter, which adds a native dependency).

**More decisions (OCR and PDF layout)**:
- **Umi-OCR** (MIT) as a second optional OCR engine, located like Tesseract. It is a portable Windows app with
  PaddleOCR or RapidOCR inside, and it has a command line and a local HTTP API. It reads Chinese, Japanese and
  screenshots better than Tesseract. Its last update was in November 2025.
- **MinerU** (Apache-2.0 with extra terms; read them first) as an optional external tool for PDF layout:
  tables, formulas and reading order, as Markdown or JSON. It needs Python and large models, so CtxDrop
  would only locate it and run its command line, as it does with LibreOffice.
- **PaddleOCR** (Apache-2.0) directly: only through Umi-OCR or an ONNX port (RapidOCR). Its Python runtime
  does not fit a single-file Windows program.
- **paperless-ngx** (GPL-3.0) is a server, not a library. Ideas to use from it: write a text layer into
  scanned PDFs (OCRmyPDF) and full-text search across files (see Bundles in section C).

**MCP protocol 2026-07-28**: this revision removes the `initialize` handshake. CtxDrop's server supports
2024-11-05 to 2025-11-25. The official C# SDK client (2.4.1) still negotiates 2025-11-25 with it, and
`McpOfficialClientTests` checks this in CI. If clients stop offering the handshake, either add the new
revision to `McpServer` or move to the official SDK (it adds the Microsoft.Extensions AI, Hosting and
Logging abstractions as dependencies).

## A wider utility library (a larger track)

Grow the action list toward a full everyday-utility library, organized in three tiers by what runs them.
CtxDrop already has about 140 actions, so this lists **only what's missing**. CtxDrop is a .NET desktop
app, so the engines are the ones it already uses: plain .NET code, Windows image decoding, FFmpeg, and the
optional tools it locates (Ghostscript, Poppler, Pandoc, Tesseract, ExifTool). Node and Python libraries
(Sharp, Pillow, pypdf) don't fit; the same jobs map onto those engines.

**Already in place**, so no new framework is needed:
- **A uniform action interface**: each action declares an id, section, which files it accepts, typed
  parameters, and a run step; the menu shows only what fits the dropped files. Third-party packs use the
  same contract (`ICtxDropPack`).
- **Chains**: saved recipes that feed one action's output into the next.
- **Background jobs** with progress, cancel, undo backups and a run history. Quick actions finish at once;
  long ones (FFmpeg, OCR) run with progress already.

### Tier 1: instant, deterministic (plain .NET; ship in batches)

| Area | Already there | To add |
|------|---------------|--------|
| Lines | sort A–Z/Z–A, reverse, shuffle, dedupe, trim, remove blanks, number | sort by length; keep or drop lines containing text or matching a regex |
| Formatting | 8 cases (upper … kebab), strip HTML, LF/CRLF, UTF-8 | normalize whitespace, wrap or unwrap at N characters, prefix/suffix every line, strip Markdown |
| Analysis | word/line count, compare two texts, extract emails/URLs/IPs/numbers | reading time and top words in the count, regex find-and-replace |
| Encoders and data | Base64, hex, URL encode/decode; JSON pretty/minify; CSV ↔ JSON | YAML and XML pretty/minify; CSV/JSON → Markdown table |
| Images | resize, fit, square, trim borders, rotate 90°, flip horizontally, gray, invert, watermark text, JPG/PNG/WEBP/AVIF/ICO, compress, compress to a size, strip metadata | crop to 16:9, 9:16, 4:3; rotate 180°; flip vertically; sepia, blur, sharpen; brightness/contrast/saturation; logo watermark; dominant colors as hex codes; photo details (camera, lens, date) |
| PDFs | merge, extract pages, split, render to images, to text, OCR, compress, images → PDF | delete, reorder and rotate pages; extract embedded images; flatten forms; add/remove a password; edit title/author; watermark |
| Documents | DOCX ↔ Markdown, Markdown ↔ HTML, conversions through LibreOffice, ebooks | Markdown → EPUB; headings as a table of contents; list all links |
| Privacy | strip metadata | redact emails, phone numbers and card-like numbers in text (rules, not a model) |
| Codes | — | QR code and barcode reader and generator (ZXing.Net, a managed library) |

### Tier 2: FFmpeg presets (one binary, many actions)

| Area | Already there | To add |
|------|---------------|--------|
| Audio | convert, trim, join, split, speed, normalize (−16 LUFS), silence, fade, volume, mono, denoise, tags | loudness target choice (−14 LUFS for YouTube and Spotify, −16, −23); 16 kHz mono speech prep |
| Video | extract audio, GIF with palette, frame at a time, frames, mute, trim, join, scale, rotate, speed, compress, compress to a size, subtitles in and out | crop to 9:16 or 1:1; flip; burn in subtitles; logo watermark; contact sheet of key frames; scene-change list (FFmpeg's scene filter, no PySceneDetect) |

### Tier 3: heavier tools, optional and offline

Each is an optional tool CtxDrop locates or offers to download, like FFmpeg: never bundled, never a cloud
service.

- **Speech to text and subtitles**: whisper.cpp (also in Context objects, B), producing `.srt`/`.vtt`.
- **Background removal**: a U2-Net or similar ONNX model through ONNX Runtime; the model is a separate
  download.
- **Upscaling**: Real-ESRGAN's standalone build.
- **Grammar and spelling**: LanguageTool running locally (needs Java). Tone rewrites are for the user's AI
  tool.
- **Stem separation** (vocals/instruments): Demucs needs Python and is large; lowest priority.

### Where to look for more recipes

- **[Nautilus Scripts](https://github.com/cfgnunes/nautilus-scripts)** (MIT, Bash): about 13 groups of
  right-click actions for Linux file managers. Use it as a checklist of everyday file tasks, not as code to
  ship, since CtxDrop can't run Bash scripts on Windows. Its groups that CtxDrop doesn't cover yet: find junk
  files (empty folders, temp files, broken links), encrypt and decrypt (an optional GPG or `age` tool), and
  "Open with". Its "download a URL" and Git actions go online, so they stay out.
- **[Contractor](https://github.com/cfgnunes/contractor)** (GPL-3, Vala): an elementary OS service that adds
  right-click entries from `.contract` files. It has no recipes of its own. It matters for the Linux port
  (Platform and packs, below): CtxDrop could write `.contract` files instead of a Windows "Send to" entry.
  Use the file format only, not its code, because of the GPL.
- **[pdfannots](https://github.com/0xabu/pdfannots)** (MIT, Python with pdfminer): exports a PDF's comments
  and highlights with page numbers and the section each sits in, as Markdown or JSON. Worth a native action,
  **"Export comments and highlights"**, rebuilt in .NET (for example with PdfPig, Apache-2.0) rather than
  shipping Python. It fits the context-object track too: each note becomes a chunk with a page citation.

**Decisions needed**: a PDF editing library for page and password work (PDFsharp, MIT, or qpdf as an
optional tool); a PDF reading library for annotations (PdfPig); ZXing.Net as a new dependency; which Tier 3 tools are worth an optional download.

## Platform and packs

- **Action packs as separate assemblies**: done for third-party packs - assemblies in
  the pack folder load through the `ICtxDropPack` contract and add external-CLI
  actions (see docs/PACKS.md). The built-in packs still ship in the one executable;
  splitting them out is possible now that the contract exists, but not planned.
- **Linux / macOS**: Core and the catalog are OS-agnostic; a port is a new
  `IPlatformServices` implementation (trash, reveal, shell integration) plus a UI.
  No date is promised.

## Still to check by hand

These changes are covered by tests but haven't been tried in these real situations. Each needs something
the development machine doesn't have:

- Dropping a real OneDrive online-only file (tests set the Offline attribute instead). Needs OneDrive set up.
- A LibreOffice conversion that runs into its time limit (at least 5 minutes). Needs a document that slow.
- The "CtxDrop did not save this change" notice on the drop target, shown on screen (the CLI side was checked).
  Put a typo in a portable copy's `config.json`, then change the theme from the drop target's menu.
- Photo details carried over from real camera and phone photos, checked in Windows' file properties
  (tests use a generated photo). Needs a real photo with camera details.
- Hearing the spoken announcements with Narrator (Ctrl+Win+Enter): in the action menu, type in the search
  box and press Down; each action should be read out, and the sample step should read its sizes. The
  announcement calls are in place and the rest was checked through UI Automation (below), but the spoken
  output itself needs a person listening.

Checked on 2026-12-09:

- **Accessibility, in the running app** (read through Windows UI Automation and MSAA, the interfaces Narrator
  uses): the search box reads "Search actions" and the list "Actions"; Down moves the selection while the
  focus stays in the search box. The Manage tabs read as page tabs, only the open one is selected, and
  Left/Right switch tabs (wrapping at the ends). With a Windows contrast theme on, Manage and the menu take
  the theme's colors.
- **The file split**: the compiled `MenuForm` and `Handlers` before and after have the same members,
  signatures and IL size (77,690 bytes); the menu and the CLI still run.

- A full release build (`package.ps1 -NoStamp`): installer, portable app and `.mcpb`, no `server.json`.
- **Find duplicates** on a real folder: 7,810 files (1.46 GB, the .NET install) in 3-4 seconds, 717 sets.
