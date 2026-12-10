# Roadmap

What's next for CtxDrop, roughly in priority order. Finished work moves to the [changelog](CHANGELOG.md).

## Next

Everything planned before has shipped. The safety foundation (pre-flight checks, verify-after-write, undo
backed by a backup store) came in v0.8.0. Multiple watch rules, action chains and shrink-to-a-set-size came in
v0.18.0. The run journal with safe resume came after v0.20.2.

1. **A short README front page**: the README opened with 15 releases of notes (217 lines) before Install.
   Keep one short "Latest" paragraph; the changelog holds the rest. *(In progress.)*
2. **Catch time-zone and language bugs in CI**: CI runs in UTC with English settings, which hid a HEIC date
   bug. Run the tests a second time in a non-UTC time zone with German settings (dates, decimal commas).
3. **A stable contract for AI agents**: nothing checks that action ids, parameter names, exit codes and MCP tool
   names stay the same between releases, and a rename silently breaks agents' scripts. Compare them to a saved
   copy in a test, so a change has to be deliberate and goes in the changelog.

## Then

4. **Accessibility pass on the newer windows**: Settings, Manage (Chains, Watch folders, Undo backups, Recent
   runs), the tile menu and the sample player, walked through with Narrator, keyboard only and the High
   contrast theme. The action menu was covered in 0.5.0.
5. **Split the two largest files**: `MenuForm.cs` (1,838 lines) and `Handlers.cs` (1,430) split by area with no
   change in behaviour, so new features stop landing in them.
6. **A manual "Check for updates"**, off by default: only when clicked, compare the running version with the
   latest GitHub release and offer the download page. No background checks, no automatic updates.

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

### A. The context object (foundation)

- **One schema, `ctxdrop.context/1`.** Each file gets an id (SHA-256), format, kind and metadata, then a
  list of chunks. Each chunk has a type (heading, paragraph, list, table, code, caption, OCR, transcript),
  its text, and a location: page, slide, sheet and cell range, timestamp, line range, or a path inside an
  archive.
- **Actions** "Extract context (JSON)" and "(Markdown)", and an MCP tool `ctxdrop_extract_context`.
- **Covered by the contract test** (Next, item 3), so AI tools can depend on the schema.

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
- The "This change isn't saved" notice on the drop target, shown on screen (the CLI side was checked).
  Put a typo in a portable copy's `config.json`, then change the theme from the drop target's menu.
- Photo details carried over from real camera and phone photos, checked in Windows' file properties
  (tests use a generated photo). Needs a real photo with camera details.

Checked on 2026-12-09:

- A full release build (`package.ps1 -NoStamp`): installer, portable app and `.mcpb`, no `server.json`.
- **Find duplicates** on a real folder: 7,810 files (1.46 GB, the .NET install) in 3-4 seconds, 717 sets.
