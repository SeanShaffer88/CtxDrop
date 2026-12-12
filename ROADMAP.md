# Roadmap

This file shows the next work for CtxDrop, approximately in sequence of priority. When work is complete, it moves to the [changelog](CHANGELOG.md).

## Current Requests and Resume Handoff — December 12, 2026

This section is the authoritative current tracker. It incorporates the user's latest changes and supersedes conflicting platform/design plans in the historical roadmap below. **Implementation is not complete and no release has been published for this work.** Keep this tracker current before ending or handing off the task.

### Delivery Scope

- Complete the entire committed remaining roadmap: text/data, image/PDF/barcode/media utilities, context extractors and cross-file context, optional local engines, verification and packaging.
- **Latest override: Windows only.** Linux and macOS releases and qualification gates are withdrawn. Preserve useful shared modules and harmless portability source; do not publish Linux/macOS binaries or spend further time completing their interfaces.
- The native WinForms application is the primary Windows interface. Keep reusable Domain/Runtime APIs and the CLI/MCP contracts compatible. The additional Avalonia host is development source unless separately qualified and explicitly included in a later scope.
- Intended next version: **0.23.0-beta.1**, currently local/unreleased. No alpha tags/releases. Build and verify concrete artifacts/notes, push verified work, merge passing PRs, then publish an authorized beta or later release and verify downloaded asset hashes.

### Every Current Interface Request

| Request | Required behavior | Current state |
|---|---|---|
| Abandoned visual systems | Do not use VaporGrid or FluentGruv. | Applied to design direction. |
| Skeuomorphic appearance | Restrained raised surfaces, bevels and recessed inputs, readable text, clear pressed/hover states. Create project mockups before design changes. | Mockups produced; native styling and first icon toolbar build observed. Final current-build checks remain. |
| Match Windows on launch | Default to Windows light/dark theme and accent; preserve saved explicit overrides; high contrast uses system colors and solid borders. | Implemented; actual Windows system-dark/red-accent observation completed. |
| Hierarchical contextual menu | Never promote conversion/resize/rotation/export/compression variants into a flat root. Use cascading parent categories. Search, favorites and recent usage preserve paths. | Shared tree and native renderer implemented and independently reviewed; dense-menu reachability fixes received focused/native probe checks. |
| Strict file-type relevance | Only genuinely applicable actions. Bounded content/type evidence before menu construction; no image edits for documents or text transforms for audio. Missing tools stay disabled within the correct category. | Implemented and tested with real/mismatched/invalid type fixtures. Legacy CLI detection remains compatible. |
| Universal utilities separate | File-specific actions first, grouped categories next, file-management controls in the separate footer; remaining universal path/hash/archive tools in one divided bottom File branch. | Tree and five-icon footer implemented; actual PDF footer observed. Final frozen-build review remains. |
| PDF and PNG examples | Provide brief resulting menu trees using actual action IDs/eligibility; do not invent unsupported conversions. | Native PDF/PNG hierarchy inspected; final examples and screenshots pending new footer. |
| Ctrl-wheel drop-box resize | Hold Ctrl and scroll while pointer is over the floating tile; preserve proportions, use logical DPI units, clamp to work area, save size/position. Locked, Edge and Minimal modes retain their constraints; ordinary/outside wheel does not resize. | Implemented; owned native WM_MOUSEWHEEL integration, persistence, bounds and lock/style/high-resolution tests passed. Physical display transitions remain separate qualification. |
| Remove bottom keyboard hints | Remove visible keyboard-navigation text from idle, running and result footers. Preserve useful keyboard commands in documentation/tooltips. | Visible hints removed in the observed footer. A stale accessible pane name was found and corrected in source; current-build verification remains. |
| Icon-only quick controls | Copy, Move, Rename, Properties and Delete use original vector icons, tooltips and accessible names. No visible text on these five buttons. Disable unavailable/busy controls. | Mockup and actual native five-button footer observed. Tooltips/accessible button names present; final phase/busy verification remains. |
| Copy | Copy actual selected files to the Windows file clipboard. Copy Path stays available separately. Do not use the clipboard to discover clicked files. | Shared interface/native adapter implemented and independently reviewed; do not overwrite the user's real clipboard in unattended tests. |
| Move | Act on the exact displayed file snapshot. Preflight the whole plan, reject collisions/aliases, never overwrite. Same-volume move and verified cross-volume copy/commit/source-removal must report partial outcomes and retained recovery paths honestly. No recursive directory operations added implicitly. | Shared service/native handle safeguards independently approved. Actual native Move and full custom-destination UI Move preserved the owned source content hash. Cross-volume routing/failure tests remain distinct from real second-filesystem qualification. |
| Move flyout | Default locations: Desktop, Documents, Downloads, Pictures, Music and Videos as available through Windows known-folder APIs. Add user-defined locations. Let users selectively hide/show defaults and add/remove custom location entries without deleting folders. Persist validated stable IDs, labels and absolute paths in normal/portable settings. Always retain Choose Folder and Manage Locations. | Implemented. Actual six-default flyout, Music hide/save/reopen persistence and picker cancellation observed. Complete custom-location UI workflow remains to verify. |
| Rename | Reuse the existing reviewed rename/backup/job pipeline; suppress duplicate menu presentation where appropriate without removing the CLI/MCP ID. | Existing action available; toolbar wiring pending. |
| Properties and hashsums | Read-only file metadata plus SHA-256, SHA-512, SHA-1, MD5 and CRC-32. Compute asynchronously in one bounded-buffer streaming pass, with cancellation and source-identity/metadata checks; discard digests for an observed changed source. Page multiple files; do not automatically hash an unbounded selection. | Service/dialog implemented. Actual Properties displayed all five digests matching independent checksum calculations for an owned PDF; large-file cancellation/page tests and final review remain. |
| Delete | Explicit exact-file/count confirmation with Cancel as default, then Windows OS Recycle Bin only. Preserve normal restore name/path. No permanent-delete fallback, no pre-trash renaming that breaks restore metadata, no emptying the user's Recycle Bin. | Recycle-only adapter independently approved. Real exact returned-item restore, occupied-original-path refusal and original name/path/hash preservation passed. An earlier owned fixture without a persisted receipt remains unresolved; its current location is unverified. |
| User-definable hold-and-click hotkey | User configures a gesture, holds it, and clicks a file; show CtxDrop at the captured mouse location. This is distinct from the existing toggle-drop-target hotkey. Resolve the actual clicked file in Explorer/Desktop, not stale selection or clipboard contents. | Specification/mockup approved; source compiles and three focused tests passed. Native Explorer resolution exposed a COM-interface issue under investigation. Full gesture qualification remains pending. |
| Continuous mouse awareness | Maintain the latest mouse coordinates in memory from Windows mouse events. No polling loop, coordinate logging/persistence, or file/UI inspection on every move. Resolve a file only when the configured hold-and-click gesture fires. | Mouse-only event-hook design implemented; lifecycle/native qualification pending. |

Hold-and-click implementation must be event-driven, opt-in/configurable, bounded and debounced. Hook callbacks must not perform file parsing, blocking COM, process execution, UI traversal or disk logging. Queue lookup/UI work safely, handle Explorer restarts and inaccessible/elevated targets, and release hooks on disable/exit. Do not swallow or replay ordinary clicks, log arbitrary keystrokes, read unrelated applications, poll idle input, change system settings, or claim support for unqualified third-party file managers. Document the final gesture/conflict and clicked-item contract after inspection. Produce a configuration/gesture mockup before implementing it.

### Remaining-Roadmap Feature Status

| Track | Local implementation/evidence | Remaining work |
|---|---|---|
| Text/data utilities | Line-length/filtering, whitespace/wrap/prefix, regex replacement, Markdown helpers, reading time/top words, YAML/XML, Markdown tables, rule-based redaction and offline EPUB are implemented with focused and real Pandoc checks. | Corrected integrated application suite passed; source-derived contract/coverage checks passed. Final post-merge gates remain. |
| Images/PDF/barcodes | Crop/effects/adjustments/logo/palette/photo, QR/barcodes, PDF page/password/metadata/watermark/images/forms/annotations implemented. Real FFmpeg/ZXing/PDF/qpdf checks and independent reviews completed. | Reuse unchanged evidence; final integrated suite and release artifacts. |
| Media presets | Loudness targets, 16 kHz mono, video crop/flip/subtitle/logo/contact sheet/scenes implemented; real outputs inspected. | Final integrated suite. |
| Context extractors | Data/Parquet profiles, heuristic code structure, PDF forms/tables, RTF/HTML semantics, optional speech/silence and video-frame OCR, bounded recursive archives implemented. Existing context schema preserved additively. | Final full suite and final review. |
| Cross-file context | Bundles, literal local search, named schema projections and citations implemented; desktop bundle search/schema actions now use the same canonical APIs as CLI/MCP. | Final integrated verification and current UI reachability check. |
| Optional local engines | All seven real CtxDrop handlers qualified: whisper.cpp, Umi-OCR, MinerU Basic/Flash, Real-ESRGAN, LanguageTool, Demucs, separate ONNX background module. No models ship. Telemetry/update opt-outs and isolated operation boundaries implemented. | Final source-correspondence review and Windows module package proof. Original tiny ONNX graph tests prove tensor/package contracts, separately from the real U2-Net fixture. |
| Private inputs/recovery | Password-file parameters masked and excluded from defaults/history/replay; job gate leaks fixed. Native cancellation/restart/explicit resume proof passed. | Retest only affected new host-busy/close behavior. |
| MCP | Additive 2026-07-28 per-request metadata/discovery with preserved legacy SDK/default/API shapes implemented and independently reviewed; fourteen focused tests passed at a prior checkpoint. | Final fifteen focused tests and the corrected integrated suite passed. |
| Portable state and shortcuts | Portable startup no longer synchronizes host Send To links; foreign shortcut ownership protected. Scratch/sweeper containment implemented and independently reviewed with 42 focused tests; no real host-oldfiles deleted. | Final applicable Windows launch/footprint observation. External runtime/OS caches remain an explicit qualification caveat. |
| Packaging/release | Windows-only revision of workflow and package helpers in progress. Existing Windows PAF/installer/MCP plus Windows archive and separate optional module are the intended release set. | Provenance/hash/notes/count checks, idempotent publication, clean source build, PR/CI/merge, beta publication and remote byte verification. |

### Supplied References and Decisions

- User supplied [tty-file](https://github.com/piotrmurach/tty-file) and [zap](https://github.com/programmersd21/zap). README/license/selected code were reviewed. Preserve the C# implementation and its existing transaction modules; no Ruby/Go runtime or copied reference implementation is bundled. See [reference decisions](docs/REFERENCE-IDEAS.md).
- Docker use was authorized and an isolated Linux GUI/integration check passed before the Windows-only override. That evidence is historical, not a remaining release obligation.
- Keep modules canonical, public contracts additive, local optional engines explicit, and all private-input/cancellation/resource/recovery boundaries intact. No cloud reasoning or implicit model downloads.
- **Preference conflicts require solutions:** treat the user's preferences as design constraints. Create a scoped mitigation or original implementation when necessary to retain the requested capability; verify the actual behavior, failure modes and tradeoffs. Do not drop a feature merely because the first available implementation conflicts with a preference. Novelty alone is not proof of correctness or a reason to bypass safety, licensing or verification.
- **Explicit user decision: avoid Microsoft C++ runtime redistribution; create replacement engines when needed.** No such DLLs have been copied or bundled. The selected next design is an original, bounded managed CPU evaluator for the U2-Net ONNX operator subset, preserving the existing model SHA-256, CLI, preprocessing, cancellation and transactional output contracts. Windows.AI.MachineLearning was investigated but not adopted because telemetry control and supported model compatibility were not established. Native ONNX Runtime remains a test-only reference until the managed replacement passes real-model numerical, performance, memory, malformed-model and packaging checks. No trained model weights ship, and general ONNX compatibility is not promised.

### Exact Resume State and Gates

- Original checkout: `C:/Users/Sean Shaffer/Repo/CtxDrop` (preserve its unrelated branch/work).
- Active implementation worktree: `C:/Users/Sean Shaffer/.codex/worktrees/ctxdrop-complete/CtxDrop`, branch `feature/complete-roadmap`.
- Last pushed checkpoint: `9f4ef457a878697b19f1e691814e3cb13142dcf1`. [Draft PR #82](https://github.com/SeanShaffer88/CtxDrop/pull/82) contains the earlier checkpoint; substantial subsequent work remains local/dirty. Do not assume PR head represents current files.
- Pending fixes #80/#81 were incorporated into this branch. Preserve their code and changelog entries.
- Current build is **in progress**: the file-management compile error was corrected, the shared service/native adapter compile and focused tests pass. The first five-icon footer, Move configuration and paged hash Properties build compiled; localization, final review and current native UI checks remain. MCP's final fifteen focused tests passed. Do not interpret those slice results as current whole-source or release success.
- Hold-and-click resolver checks passed against an owned Explorer folder: clicking a PDF and a TXT with the same visible base name resolved each exact extension, while blank space returned no file despite retained selection. Physical held-key input, Desktop behavior and complete hook lifecycle qualification remain open.
- One GUID-named owned recycle fixture was successfully recycled but its returned-item restore failed with COM error `0x80070483`. Its unique original folder is retained under the task's `work/` directory for scoped recovery. Do not enumerate or empty unrelated trash, claim restore proof, or create another fixture before preserving a recovery receipt.
- Resume on December 12: existing agent assignments were reactivated after the prior interrupted session. Reconcile their actual availability and saved evidence before assigning source ownership; no final managed-engine specification or replacement implementation had been saved at intake.
- Working ownership: Implementer owns shared file-management/known-folder/settings/hash logic and native menu/footer/Properties/Move UI; Architect owns hold-and-click inspection/specification and subsequent Windows implementation plus Windows-only release helpers; independent Auditor reviews final changes and evidence. Coordinate shared source/build ownership. Do not revert others' edits.
- User-facing mockups/reports: `C:/Users/Sean Shaffer/Documents/Codex/2026-12-10/c-users-sean-shaffer-repo-ctxdrop/outputs`. Intermediate evidence/scripts are in adjacent `work/`. These paths are local handoff locations, not shipped program dependencies.
- Earlier full checkpoint: 1,081 tests passed; many later focused/real-engine checks also passed. **A new final full suite is still required.** Latest exact evidence pointers are in `outputs/ctxdrop-verification-progress.md` and DevTools `runs/` result files.
- Test isolation issue was found: earlier tests could use normal CtxDrop state. Both test projects now copy a portable marker into their output. Subsequent isolated checks left observed normal-state metadata unchanged; earlier writes are not reconstructed and user data was not reset. Preserve that limitation in final evidence.
- Resumed native check found an `AppHost.Dispose` double-disposal crash after normal Escape close. The targeted idempotent correction, owned STA regression and fresh visible native Close check passed. Keep the original failed-build evidence separate.
- December 12 current gates: footer/file-management frozen slice independently approved with 52 focused tests and real recycle/restore/Move proof. Fresh dense PNG menu and custom-destination Move UI passed; hidden native hook lifecycle/anchor harness passed. First integrated Release suite had 1,185 passes and two failures. Recent leaf presentation, strict MinerU extension eligibility and obsolete assertions were corrected and independently approved; the next integrated suite passed all 1,200 tests with no failures/skips. Actual renamed-PDF MinerU execution passed. The managed replacement passes early real-model parity, cancellation, repeated-inference, unit and packed-consumer checks; its final independent audit/artifact gates remain.
- Fetched main is `b0c4f74`, with newer six-design themes, icon-only drop-box default and Drop/Release labels. Preserve those during reconciliation. Keep this task's System theme/color defaults, saved overrides, high contrast, Ctrl-wheel, held click, file toolbar and portable safety. The new optional Quick Actions strip entry remains a prototype roadmap item.
- Final merged candidate passed **1,264 tests** with zero failures/skips and coverage files from all four test projects. Upstream main `b0c4f74` themes/labels/packaging changes were reconciled and independently reviewed. The managed engine has 37 unit tests, scalar fallback and real-model/transaction/packed/self-contained execution proof. The complete custom Move favorite UI flow now saves correctly; a discovered type-name display bug was fixed and live-retested. Release source/artifact/CI gates remain open.
- A later metadata observation found normal-profile timestamps at 12:50–12:51 UTC, after the earlier unchanged-profile trials. Attribution is unknown; user/other-task activity is being checked. No profile contents were read or reset, and this observation is not proof of a portable test write. Preserve this uncertainty rather than claiming a universal clean footprint.
- Next order: finish all current requests; compile and targeted-fix; independent review; regenerate agent contract/coverage/localization; full Release tests; independent packed-module consumers; current Windows native UI and owned move/trash/hash/gesture proofs; clean commit/push and passing CI/PR merge; verified Windows release artifacts/notes; beta-or-later tag/release; download and compare every asset's SHA-256.
- Report unavailable physical/manual checks accurately: real OneDrive placeholders, unusually slow LibreOffice, real-camera metadata, Narrator listening, physical monitor/DPI transitions and installer lifecycle are not established by mocks, UI Automation, screenshots or static package checks.
- Every progress update includes estimated percentage and remaining ETA; report 100% only after requested work and applicable verification are complete. When resuming, inspect current `git status`, this tracker, agent evidence and actual source before rebuilding or publishing.

## Historical Roadmap and Research Scope

The sections below retain the original requirements and references. Their future-tense descriptions and former cross-platform plans are historical; use the current tracker above for completion state and Windows-only delivery scope.

## Next

All the work that was planned before is released. The safety base (pre-flight checks, a check after each write, undo with a backup store) came in v0.8.0. Multiple watch rules, action chains and shrink-to-a-set-size came in v0.18.0. The run journal with a safe continue came after v0.20.2.

These items are also complete (refer to the changelog): a short README front page, a CI run in a different time zone and language, a stable contract for AI agents, an accessibility check of the newer windows, a split of the two largest files, and a manual "Check for updates". The next item comes from the tracks below.

## Quick Actions strip (prototype)

Try the compact expanding-label pattern on an **optional** strip for Choose files, Paste, Recent runs, and Settings. Reuse the existing actions. Reveal the focused or hovered label in reserved space; keep every button and the drop hit area in place. Use CtxDrop's own themes and a restrained raised-tile look, not the sample's glow.

- Do not open or animate the strip during a file drag. Keep the normal drop, tray, and right-click paths unchanged.
- Show the same label on keyboard focus; keep accessible names and a visible focus outline. Provide a labels-always-visible option and respect reduced motion.
- Check the compact layout at 100%, 150%, and 200% display scale and with a long translated label. If labels do not fit, keep them legible in the existing menu instead of moving controls.

Prototype and compare it with the current menu before enabling it by default.

## First-drop experience (planned)

- Show up to three useful, available actions for the first drop. Keep **More actions** and Search in reach. Do not start an action until the user chooses it.
- Reuse the existing output planner to show what will be written, where it will go, and whether the original will change. Do not guess at filenames.
- Verify the same flow without a mouse: choose files, move focus to an action, check the output, and run or cancel. Verify that Narrator announces the selected file or file count, the action, and the result without repeating every progress tick.

## Context objects (a larger track)

CtxDrop will make a **structured context object** from each dropped file, not one block of text. The object has the parts of the file, and each part has a citation that shows where it came from. Thus each file type becomes useful to AI tools, which can extract, search, change and verify it.

**How it agrees with the rules of CtxDrop.** CtxDrop operates offline, with no cloud APIs and no telemetry
([out of scope](docs/KNOWN_ISSUES.md)). Thus the work is divided:

- **CtxDrop extracts.** Local parsers and the optional tools that CtxDrop already finds (Tesseract, Poppler,
  Pandoc, ExifTool, FFmpeg) make the context object. The same input always gives the same output.
- **Your AI tool does the reasoning.** Summaries, questions and answers, action items from text, sentiment and
  critique come from the AI tool of the user (Claude, Codex and others). The AI tool reads the object through
  MCP or the CLI.
- A model in the app would always be local, the user would have to turn it on, and it would be off by
  default. It is not in the plan.

Approximately 20 actions already extract the raw parts: PDF text, OCR, subtitles, frames, Markdown
conversion, archive lists and photo details. This track gives them one shape, with citations.

### A. The context object (base): complete

The schema `ctxdrop.context/1`, the actions "Extract context (JSON)" and "(Markdown)" and the MCP tool
`ctxdrop_extract_context` are in CtxDrop (refer to the changelog and [docs/AI.md](docs/AI.md)). The first extractors are
text and code (blocks with line ranges), Markdown, CSV/TSV, Word `.docx` and ZIP lists. The agent
contract test covers the tool.

Section B has started. These file types are in CtxDrop: PDF (page text through Poppler; CtxDrop removes headers and footers that repeat,
and names the pages that have no text layer), PowerPoint `.pptx` (slide titles, text, table rows and speaker notes), Excel `.xlsx`
(rows that are not empty, in groups of 50, cited as `Sheet!B1:D50`), OpenDocument `.odt`, `.ods` and `.odp` (also flat XML
and templates), and comments and tracked changes in Word and OpenDocument text files. Images (size, safe photo details, and OCR text with pixel boxes) and OCR
for PDF pages that have no text layer are also in CtxDrop. Both use Tesseract when it is installed, and OCR chunks have
`tier: "ocr"`. Work that remains in B: PDF tables and form fields (they need a PDF reading library, PdfPig; see the decisions), audio transcripts (they need whisper.cpp; see the decisions), segments at silence, and key frames of video with OCR. Audio and video files, and `.srt` and `.vtt` files, already give their details, chapters and subtitle cues, cited by time.

### B. Extractors for each file type (local, with the same output each time)

| Type | What it extracts |
|------|------------------|
| Documents (DOCX, ODT, RTF, HTML, MD, TXT) | Heading tree, lists, tables, comments and tracked changes, clean Markdown |
| PDFs | Text with page citations in reading order, tables, form fields (AcroForm), without repeated headers and footers; OCR only for pages with no text layer |
| Images | OCR text with positions (Tesseract), screenshot text, photo details, dimensions |
| Audio | Transcript with timestamps through **whisper.cpp as an optional tool** (the known FFmpeg build has no speech-to-text); chapters and segments at silence |
| Video | Key frames at scene changes with timestamps (FFmpeg), subtitle tracks, transcript of the audio, OCR of on-screen text in key frames |
| Spreadsheets and data (CSV, XLSX, ODS, JSON) | For each sheet: columns, types, empty counts, ranges, outliers; Parquet needs a reader library (not decided) |
| Presentations (PPTX, ODP) | Slide by slide: title, text and speaker notes. CtxDrop cannot read Keynote files without a Mac; export them to PPTX first |
| Code and configuration (PY, TS, YAML, SQL, SH, …) | Language, outline (functions, classes), imports and dependencies, routes and endpoints, configuration keys |
| Archives (ZIP, TAR, 7Z) | Tree with sizes and hashes; the files in the archive go through their own extractors, in the current extraction limits |

### C. Across files

1. **Citations everywhere**: each chunk has the file id, the format and the location. Thus an answer that
   uses the chunk can point to page 4, or to 12:31 in a recording.
2. **Bundles**: one context file for a full drop, a folder or an archive, with a local full-text search
   of its chunks. The compare actions of CtxDrop already align two documents. The AI tool compares a
   recording with a document, or a screenshot with a log and code.
3. **Tiers by cost**: text layers first, OCR only on pages that have no text layer, transcripts and key-frame
   OCR only when the user asks. The object records which tier made each chunk.
4. **Output schemas**: named JSON Schemas in CtxDrop (Contacts, Action items, Line items, Risks). CtxDrop
   fills the parts that it can fill with the same result each time: emails, links, form fields, table rows.
   CtxDrop gives the other parts to the AI tool, with the schema.

**Not in CtxDrop**: summaries, sentiment, critique of text, identification of different speakers, and values
read from charts. These need a language model or a vision model, so the AI tool of the user does them from
the context object.

**Decisions that are necessary before the work starts**: whisper.cpp as an optional tool; a Parquet reader
library; a code outliner (simple patterns, or tree-sitter, which adds a native dependency).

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

Make the action list larger, until it is a full library of everyday utilities, in three tiers by the program
that runs them. CtxDrop already has approximately 140 actions, so this section lists **only what is
missing**. CtxDrop is a .NET desktop app, so it uses the engines that it already has: plain .NET code,
Windows image decoding, FFmpeg, and the optional tools that it finds (Ghostscript, Poppler, Pandoc,
Tesseract, ExifTool). Node and Python libraries (Sharp, Pillow, pypdf) are not a good fit. The engines above
can do the same jobs.

**These parts are already available**, so no new framework is necessary:
- **One action interface**: each action declares an id, a section, the files that it accepts, typed
  parameters and a run step. The menu shows only the actions that can use the dropped files. Packs from
  other people use the same contract (`ICtxDropPack`).
- **Chains**: saved recipes that send the output of one action to the next action.
- **Background jobs** with progress, cancel, undo backups and a run history. Quick actions complete
  immediately. Long actions (FFmpeg, OCR) already show progress.

### Tier 1: immediate, the same output each time (plain .NET; release in batches)

| Area | Already there | To add |
|------|---------------|--------|
| Lines | sort A–Z/Z–A, reverse, shuffle, remove duplicates, trim, remove empty lines, number | sort by length; keep or remove lines that contain text or match a regex |
| Formatting | 8 cases (upper … kebab), strip HTML, LF/CRLF, UTF-8 | make white space the same, wrap or unwrap at N characters, add a prefix/suffix to each line, strip Markdown |
| Analysis | word/line count, compare two texts, extract emails/URLs/IPs/numbers | reading time and top words in the count, regex find and replace |
| Encoders and data | Base64, hex, URL encode/decode; JSON pretty/minify; CSV ↔ JSON | YAML and XML pretty/minify; CSV/JSON → Markdown table |
| Images | resize, fit, square, trim borders, rotate 90°, flip horizontally, gray, invert, watermark text, JPG/PNG/WEBP/AVIF/ICO, compress, compress to a size, strip metadata | crop to 16:9, 9:16, 4:3; rotate 180°; flip vertically; sepia, blur, sharpen; brightness/contrast/saturation; logo watermark; main colors as hex codes; photo details (camera, lens, date) |
| PDFs | merge, extract pages, split, render to images, to text, OCR, compress, images → PDF | delete, change the sequence of and rotate pages; extract embedded images; flatten forms; add/remove a password; edit title/author; watermark |
| Documents | DOCX ↔ Markdown, Markdown ↔ HTML, conversions through LibreOffice, ebooks | Markdown → EPUB; headings as a table of contents; list all links |
| Privacy | strip metadata | hide emails, phone numbers and numbers that look like card numbers in text (rules, not a model) |
| Codes | — | QR code and barcode reader and generator (ZXing.Net, a managed library) |

Implemented locally for the next release: the remaining line operations, white-space normalization,
paragraph wrap/unwrap, line prefix/suffix, common Markdown stripping, regex replacement, reading-time
and frequent-word counts, XML formatting/minification, and CSV/JSON to Markdown tables. These transforms
use the existing job pipeline and preserve the original files. YAML formatting, privacy redaction,
Markdown headings and links, and offline Markdown-to-EPUB through optional Pandoc are also implemented.
See [the text utility guide](docs/TEXT-UTILITIES.md) for precise limits and format support.

### Tier 2: FFmpeg presets (one binary, many actions)

| Area | Already there | To add |
|------|---------------|--------|
| Audio | convert, trim, join, split, speed, normalize (−16 LUFS), silence, fade, volume, mono, denoise, tags | a choice of loudness target (−14 LUFS for YouTube and Spotify, −16, −23); 16 kHz mono for speech tools |
| Video | extract audio, GIF with palette, one frame, frames, mute, trim, join, scale, rotate, speed, compress, compress to a size, subtitles in and out | crop to 9:16 or 1:1; flip; burn in subtitles; logo watermark; contact sheet of key frames; list of scene changes (the scene filter of FFmpeg, no PySceneDetect) |

### Tier 3: larger tools, optional and offline

Each is an optional tool that CtxDrop finds or offers to download, as it does for FFmpeg. It is never
included in CtxDrop and never a cloud service.

- **Speech to text and subtitles**: whisper.cpp (also in Context objects, B), which makes `.srt`/`.vtt` files.
- **Background removal**: a U2-Net or similar ONNX model through ONNX Runtime. The model is a separate
  download.
- **Upscaling**: the standalone build of Real-ESRGAN.
- **Grammar and spelling**: LanguageTool that runs locally (needs Java). The AI tool of the user does changes
  of tone.
- **Stem separation** (vocals/instruments): Demucs needs Python and is large. This has the lowest priority.

### Where to look for more recipes

- **[Nautilus Scripts](https://github.com/cfgnunes/nautilus-scripts)** (MIT, Bash): approximately 13 groups of
  right-click actions for Linux file managers. Use it as a checklist of everyday file tasks, not as code to
  include, because CtxDrop cannot run Bash scripts on Windows. The groups that CtxDrop does not have: find
  unwanted files (empty folders, temporary files, broken links), encrypt and decrypt (an optional GPG or
  `age` tool), and "Open with". Its "download a URL" and Git actions use the internet, so they stay out.
- **[Contractor](https://github.com/cfgnunes/contractor)** (GPL-3, Vala): an elementary OS service that adds
  right-click entries from `.contract` files. It has no recipes. It is important for the Linux version
  (Platform and packs, below): CtxDrop can write `.contract` files in place of a Windows "Send to" entry.
  Use only the file format, not its code, because of the GPL.
- **[pdfannots](https://github.com/0xabu/pdfannots)** (MIT, Python with pdfminer): exports the comments and
  highlights of a PDF with page numbers. CtxDrop now has a separate **Export PDF comments and highlights**
  action with JSON output. It uses PdfPig, not Python. It does not add comments to the PDF text sent to AI.

**Decisions that are necessary**: a PDF editing library for page and password work (PDFsharp, MIT, or qpdf
as an optional tool); a PDF reading library for annotations (PdfPig); ZXing.Net as a new dependency; which
Tier 3 tools are worth an optional download.

## Platform and packs

- **Action packs as separate assemblies**: complete for packs from other people. Assemblies in the pack
  folder load through the `ICtxDropPack` contract and add external-CLI actions (refer to docs/PACKS.md). The
  built-in packs are still in the one executable. Now that the contract exists, it is possible to move them
  into separate assemblies, but this is not in the plan.
- **Linux / macOS**: Core and the catalog do not depend on one operating system. A port needs a new
  `IPlatformServices` implementation (trash, reveal, shell integration) and a UI. There is no date.

## Still to check by hand

Tests cover these changes, but nobody tried them in these real conditions. Each check needs something that
the development computer does not have:

- Drop a real OneDrive online-only file (the tests set the Offline attribute). Needs OneDrive.
- A LibreOffice conversion that gets to its time limit (a minimum of 5 minutes). Needs a document that is
  that slow.
- The "CtxDrop did not save this change" notice on the drop target, on the screen (the CLI side is checked).
  Put an error in the `config.json` of a portable copy. Then change the theme from the menu of the drop
  target.
- Photo details that CtxDrop copies from real camera and phone photos, checked in the file properties of
  Windows (the tests use a generated photo). Needs a real photo with camera details.
- The spoken announcements in Narrator (Ctrl+Win+Enter): in the action menu, type in the search box and
  push Down. Narrator must read each action, and it must read the sizes in the sample step. The
  announcement calls are in the code, and the other parts were checked through UI Automation (below). A
  person must listen to the spoken output.

Checked on 2026-12-09:

- **Accessibility, in the running app** (read through Windows UI Automation and MSAA, the interfaces that
  Narrator uses): the search box reads "Search actions" and the list reads "Actions". Down moves the
  selection while the focus stays in the search box. The Manage tabs read as page tabs, only the open tab is
  selected, and Left/Right change the tab (from the last tab to the first, and the opposite). With a Windows
  contrast theme on, Manage and the menu use the colors of the theme.
- **The file split**: the compiled `MenuForm` and `Handlers` before and after the split have the same
  members, signatures and IL size (77,690 bytes). The menu and the CLI still run.

- A full release build (`package.ps1 -NoStamp`): installer, portable app and `.mcpb`, no `server.json`.
- **Find duplicates** on a real folder: 7,810 files (1.46 GB, the .NET install) in 3-4 seconds, 717 sets.

Local implementation checkpoint: the image/barcode, PDF editing/extraction and audio/video utility actions described above are now implemented for the next release. See [image, PDF and media utility behavior and bounds](docs/IMAGE-PDF-MEDIA.md). Final integrated verification and cross-platform qualification remain separate gates; this note does not mark the full roadmap complete.
