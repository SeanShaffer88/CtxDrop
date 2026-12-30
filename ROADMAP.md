# Roadmap
See the [quality gap checklist](docs/QUALITY-GAP-CHECKLIST.md) for the 1.5.0 usability, safety, accessibility, and automation audit.

This file shows the next work for CtxDrop, approximately in sequence of priority. When work is complete, it moves to the [changelog](CHANGELOG.md).

## Current release work

[CtxDrop 1.10.0](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v1.10.0) is the published Windows 11 x64 release at the December 22, 2026 checkpoint. It adds file sort previews, shortcut help, code structure and drive information, TAR conversion, and restricted MCP mode, and updates the affected YAML dependency. The exact published packages passed Windows installer, PortableApps, standalone CLI, and MCP checks. The 1.10.1 safety candidate adds bounded media verification, watch-log privacy and conservative recovery; the earlier release evidence does not qualify these later packages. The exact 1.10.1 candidate subsequently passed its required gates and is [published stable](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v1.10.1); all six public artifacts were verified. The older 1.10.0 checkpoint remains historical. [1.11.0](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v1.11.0) was the next published stable release. Its exact package qualification covered the bounded desktop ZIP selection workflow, Windows installer lifecycle, PortableApps upgrade and relocation, standalone CLI and MCP checks. [1.12.0](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v1.12.0) is the current published stable release. It adds the fixed-drive tray inspector, archive integrity and diagnostic redaction fixes; its exact native and package checks passed within the documented scope. The 1.13.0 source candidate adds a read-only TAR browser and deliberately makes broad 7-Zip extraction unavailable. It is not released.

Use the [action gap checklist](docs/ACTION-GAP-CHECKLIST.md) and [quality gap checklist](docs/QUALITY-GAP-CHECKLIST.md) as the active backlog. The old beta/1.0 handoffs and historical feature tables below are evidence of their checkpoints, not a second to-do list. The [generated coverage](docs/COVERAGE.md) counts registered IDs, not executable routes on a particular computer or end-to-end proofs.

1. **Make existing capabilities easier to find and check.** Expose bounded read-only inspection, report applicability and runtime readiness for conversion routes, and use the existing dry-run plan for a desktop review where possible. Keep old action IDs and saved chains compatible. Do not execute a hidden fallback or intermediate route.
2. **Make writes safer and more predictable.** Review destination and conflict handling, guard protected locations and links, bound inputs/tools/outputs, and verify Undo, cancellation and restart separately. Keep risky CLI/MCP operations behind explicit scope and permission checks.
3. **Fill remaining format and workflow gaps.** Use the action checklist. Describe conversion fidelity and optional-engine limits before a run. Keep models/tools optional and local. Leave Windows shell, distribution and device-specific checks separate from action unit tests.

| Release check | Evidence required |
|---|---|
| Source and packages | Commit release notes and test the versioned source. Stage the exact MSI, PortableApps package, standalone ZIP and MCP bundle; check any separate module and all hashes. |
| Native Windows | Test Settings uninstall, applicable upgrade/migration, reinstall and data preservation on Windows 11 x64. Physical mixed-DPI transitions, Narrator speech and physical gestures are separate from injected UI tests. |
| Language | English supported. The other nine locales remain community previews pending native-speaker review; test RTL separately from culture-run success. |
| Publication | Promote the exact staged package after the checks required for that release. Verify downloaded bytes and preserve prior releases. |

## Approved next archive batch — December 23, 2026

Reference: [WinRust's native file manager and benchmark](https://github.com/HuhDept/WinRust#benchmark). Its ZIP result is a single cached-data measurement against PowerShell, not an established CtxDrop speedup. These changes are approved; their status differs. ZIP browsing and selective extraction shipped in 1.11.0. The existing compression baseline remains the comparison point; do not claim a faster parallel engine without equivalent measured evidence. A source-only successor adds bounded USTAR metadata browsing, not TAR extraction. Preserve existing action IDs, menus and run contracts.

- **Parallel ZIP:** [qualification plan](docs/PARALLEL-ZIP-QUALIFICATION-PLAN.md). Establish the existing CtxDrop engine baseline first. Compare bounded parallel compression with equivalent output quality, entry names, Unicode, empty files/directories, many small files, one large file, mixed data, warm and cold cache, elapsed time, CPU, memory and archive integrity. Use at least several repeat trials on synthetic fixtures; disclose compression-size differences and cancel/partial/failure behavior. Keep the existing safe engine unless the alternative has a measured worthwhile benefit. Do not spawn one process per file or exhaust memory; remain offline.
- **Archive browser and selective extraction:** preview bounded entry names, sizes, types and compression method without extraction. Select files/folders, display proposed destination/conflicts/scope, block traversal, device/UNC/ADS paths, absolute paths, reparse/link escapes, duplicate or case-colliding names, special entries, expansion bombs and unsafe overwrites. Validate source identity and selected entries again before writing. Preserve cancellation, atomic outputs, recoverable journal and exact outcome reporting.
- **Read-only TAR extension (candidate):** Browse one ordinary uncompressed USTAR archive from the desktop menu using the existing strict TAR parser and guarded local NTFS read handle. View names, file/folder types, and sizes only; no payload verification, extraction, output, clipboard, saved run, or optional engine. The preceding source checkpoint f1e1a13 regenerated the coverage catalog, compiled both source sides and passed the focused tests (81 total, including TAR, extraction refusal and the internal contract). Full coverage, final versioned source checks, real menu/Narrator and package qualification are still pending.
- **7z optional extraction (safety hold in source candidate):** The existing broad route is deliberately unavailable, with stable ID retained. Its generic runner admitted nonzero partial output. See [reopening gates](docs/ARCHIVE-EXTRACTION-SAFETY-HOLD.md) and the unconnected [raw metadata pilot](docs/7Z-RAW-METADATA-PILOT.md). Before enabling, review a maintained offline engine and its redistribution license/verification; retain existing ZIP/TAR routes. Do not fetch or run arbitrary code automatically. Protect password handling, limits and destination validation; hide routes until applicable and engine-ready. Test malformed, encrypted, unsupported, nested and oversized archives; no implicit destructive actions or system-shell replacement.

Use a coherent PR, focused tests during development, and one integrated full release/native qualification. Performance experiments receive no speed claim until measured. CtxDrop remains an offline contextual file tool, not an Explorer replacement or drive-wide index.

## Verified Beta Delivery — December 12, 2026

[CtxDrop 0.23.0-beta.1](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v0.23.0-beta.1) is published for Windows x64 from `a51b54bff4d8a62b3e0fdebf8520e78cccb64284`. All 1,312 tests passed; the exact-source [CI](https://github.com/SeanShaffer88/CtxDrop/actions/runs/48996997668), [Windows and alternate-language tests](https://github.com/SeanShaffer88/CtxDrop/actions/runs/48996997691), and [reusable modules/packages](https://github.com/SeanShaffer88/CtxDrop/actions/runs/48996997701) passed. Independent review verified all five packages plus SHA256SUMS after download, the exact tag target and Unicode release notes.

The requested implementation is complete for this Windows beta. Physical held-click/Desktop behavior, other monitor/DPI contexts, Narrator and installer lifecycle remain manual qualification work. The historical pre-publication snapshots below do not override this delivered status; published artifacts and tag remain immutable.

## Current Requests and Resume Handoff — December 12, 2026

This historical tracker records the beta implementation scope and supersedes older conflicting platform/design plans below. The Current release work section above governs 1.0 qualification. **Source review and earlier beta checks do not qualify new release artifacts.**

### Delivery Scope

- Complete the entire committed remaining roadmap: text/data, image/PDF/barcode/media utilities, context extractors and cross-file context, optional local engines, verification and packaging.
- **Latest override: Windows only.** Linux and macOS releases and qualification gates are withdrawn. Preserve useful shared modules and harmless portability source; do not publish Linux/macOS binaries or spend further time completing their interfaces.
- The native WinForms application is the primary Windows interface. Keep reusable Domain/Runtime APIs and the CLI/MCP contracts compatible. The additional Avalonia host is development source unless separately qualified and explicitly included in a later scope.
- Version: **0.23.0-beta.1**. Check the GitHub release and verification report for publication status. No alpha tags/releases. Build and verify concrete artifacts/notes, push verified work, merge passing PRs, then publish an authorized beta or later release and verify downloaded asset hashes.

### Every Current Interface Request

| Request | Required behavior | Current state |
|---|---|---|
| Abandoned visual systems | Do not use VaporGrid or FluentGruv. | Applied to design direction. |
| Skeuomorphic appearance | Restrained raised surfaces, bevels and recessed inputs, readable text, clear pressed/hover states. Create project mockups before design changes. | Implemented and independently reviewed. Mockups, actual theme-painter comparisons, current PDF/PNG layout and visible native menu checks passed. |
| Match Windows on launch | Default to Windows light/dark theme and accent; preserve saved explicit overrides; high contrast uses system colors and solid borders. | Implemented; actual Windows system-dark/red-accent observation completed. |
| Hierarchical contextual menu | Never promote conversion/resize/rotation/export/compression variants into a flat root. Use cascading parent categories. Search, favorites and recent usage preserve paths. | Shared tree and native renderer implemented and independently reviewed; dense-menu reachability fixes received focused/native probe checks. |
| Strict file-type relevance | Only genuinely applicable actions. Bounded content/type evidence before menu construction; no image edits for documents or text transforms for audio. Missing tools stay disabled within the correct category. | Implemented and tested with real/mismatched/invalid type fixtures. Legacy CLI detection remains compatible. |
| Universal utilities separate | File-specific actions first, grouped categories next, file-management controls in the separate footer; remaining universal path/hash/archive tools in one divided bottom File branch. | Implemented and independently reviewed. Current PDF/PNG cascading menus retain the separate five-icon footer and divided bottom File branch. |
| PDF and PNG examples | Provide brief resulting menu trees using actual action IDs/eligibility; do not invent unsupported conversions. | Actual PDF/PNG hierarchy, icon footer and stable action-preview geometry passed native checks; examples are in docs/CONTEXTUAL-MENUS.md. |
| Ctrl-wheel drop-box resize | Hold Ctrl and scroll while pointer is over the floating tile; preserve proportions, use logical DPI units, clamp to work area, save size/position. Locked, Edge and Minimal modes retain their constraints; ordinary/outside wheel does not resize. | Implemented; owned native WM_MOUSEWHEEL integration, persistence, bounds and lock/style/high-resolution tests passed. Physical display transitions remain separate qualification. |
| Remove bottom keyboard hints | Remove visible keyboard-navigation text from idle, running and result footers. Preserve useful keyboard commands in documentation/tooltips. | Visible keyboard hints and the stale accessible pane hint were removed. Current native layout and visible PDF/PNG checks passed. |
| Icon-only quick controls | Copy, Move, Rename, Properties and Delete use original vector icons, tooltips and accessible names. No visible text on these five buttons. Disable unavailable/busy controls. | Implemented and independently reviewed. Five vector buttons, tooltips, accessible names and phase/busy guards passed focused checks; visible native footer checks passed. |
| Copy | Copy actual selected files to the Windows file clipboard. Copy Path stays available separately. Do not use the clipboard to discover clicked files. | Shared interface/native adapter implemented and independently reviewed; do not overwrite the user's real clipboard in unattended tests. |
| Move | Act on the exact displayed file snapshot. Preflight the whole plan, reject collisions/aliases, never overwrite. Same-volume move and verified cross-volume copy/commit/source-removal must report partial outcomes and retained recovery paths honestly. No recursive directory operations added implicitly. | Shared service/native handle safeguards independently approved. Actual native Move and full custom-destination UI Move preserved the owned source content hash. Cross-volume routing/failure tests remain distinct from real second-filesystem qualification. |
| Move flyout | Default locations: Desktop, Documents, Downloads, Pictures, Music and Videos as available through Windows known-folder APIs. Add user-defined locations. Let users selectively hide/show defaults and add/remove custom location entries without deleting folders. Persist validated stable IDs, labels and absolute paths in normal/portable settings. Always retain Choose Folder and Manage Locations. | Implemented. Actual six-default flyout, Music hide/save/reopen persistence and picker cancellation observed. Complete Add Location, Save and reopen workflow passed; readable label/path rows were fixed and live-retested. |
| Rename | Reuse the existing reviewed rename/backup/job pipeline; suppress duplicate menu presentation where appropriate without removing the CLI/MCP ID. | Toolbar uses the existing reviewed rename pipeline and exact file snapshot; independently reviewed. |
| Properties and hashsums | Read-only file metadata plus SHA-256, SHA-512, SHA-1, MD5 and CRC-32. Compute asynchronously in one bounded-buffer streaming pass, with cancellation and source-identity/metadata checks; discard digests for an observed changed source. Page multiple files; do not automatically hash an unbounded selection. | Implemented and independently reviewed. Actual Properties displayed all five digests matching independent calculations for an owned PDF. Real large-file dialog cancellation remains separately unqualified. |
| Delete | Explicit exact-file/count confirmation with Cancel as default, then Windows OS Recycle Bin only. Preserve normal restore name/path. No permanent-delete fallback, no pre-trash renaming that breaks restore metadata, no emptying the user's Recycle Bin. | Recycle-only adapter independently approved. Real exact returned-item restore, occupied-original-path refusal and original name/path/hash preservation passed. An earlier owned fixture without a persisted receipt remains unresolved; its current location is unverified. |
| User-definable hold-and-click hotkey | User configures a gesture, holds it, and clicks a file; show CtxDrop at the captured mouse location. This is distinct from the existing toggle-drop-target hotkey. Resolve the actual clicked file in Explorer/Desktop, not stale selection or clipboard contents. | Owned Explorer exact-file resolution, blank-space rejection and native hook lifecycle/anchor tests passed. Physical held-click and Desktop behavior remain unqualified. |
| Continuous mouse awareness | Maintain the latest mouse coordinates in memory from Windows mouse events. No polling loop, coordinate logging/persistence, or file/UI inspection on every move. Resolve a file only when the configured hold-and-click gesture fires. | Event-driven implementation and native enable/reconfigure/disable/dispose lifecycle checks passed; no polling loop was added. |

Hold-and-click implementation must be event-driven, opt-in/configurable, bounded and debounced. Hook callbacks must not perform file parsing, blocking COM, process execution, UI traversal or disk logging. Queue lookup/UI work safely, handle Explorer restarts and inaccessible/elevated targets, and release hooks on disable/exit. Do not swallow or replay ordinary clicks, log arbitrary keystrokes, read unrelated applications, poll idle input, change system settings, or claim support for unqualified third-party file managers. Document the final gesture/conflict and clicked-item contract after inspection. Produce a configuration/gesture mockup before implementing it.

### Remaining-Roadmap Feature Status

| Track | Local implementation/evidence | Pre-publication remaining work (historical snapshot) |
|---|---|---|
| Text/data utilities | Line-length/filtering, whitespace/wrap/prefix, regex replacement, Markdown helpers, reading time/top words, YAML/XML, Markdown tables, rule-based redaction and offline EPUB are implemented with focused and real Pandoc checks. | Implemented and independently reviewed; integrated solution and affected native UI checks passed. Final release-artifact and publication gates remain. |
| Images/PDF/barcodes | Crop/effects/adjustments/logo/palette/photo, QR/barcodes, PDF page/password/metadata/watermark/images/forms/annotations implemented. Real FFmpeg/ZXing/PDF/qpdf checks and independent reviews completed. | Implemented and independently reviewed; integrated solution and affected native UI checks passed. Final release-artifact and publication gates remain. |
| Media presets | Loudness targets, 16 kHz mono, video crop/flip/subtitle/logo/contact sheet/scenes implemented; real outputs inspected. | Implemented and independently reviewed; integrated solution and affected native UI checks passed. Final release-artifact and publication gates remain. |
| Context extractors | Data/Parquet profiles, heuristic code structure, PDF forms/tables, RTF/HTML semantics, optional speech/silence and video-frame OCR, bounded recursive archives implemented. Existing context schema preserved additively. | Implemented and independently reviewed; integrated solution and affected native UI checks passed. Final release-artifact and publication gates remain. |
| Cross-file context | Bundles, literal local search, named schema projections and citations implemented; desktop bundle search/schema actions now use the same canonical APIs as CLI/MCP. | Implemented and independently reviewed; integrated solution and affected native UI checks passed. Final release-artifact and publication gates remain. |
| Optional local engines | All seven real CtxDrop handlers qualified: whisper.cpp, Umi-OCR, MinerU Basic/Flash, Real-ESRGAN, LanguageTool, Demucs, separate managed U2netp background module. No models ship. Telemetry/update opt-outs and isolated operation boundaries implemented. | Independent source/PE review, actual model checks and packed/self-contained module consumption passed. Final release-archive verification remains. |
| Private inputs/recovery | Password-file parameters masked and excluded from defaults/history/replay; job gate leaks fixed. Native cancellation/restart/explicit resume proof passed. | Native cancellation/restart/explicit resume and affected lifecycle/busy checks passed; retain separately documented real-world limits. |
| MCP | Additive 2026-07-28 per-request metadata/discovery with preserved legacy SDK/default/API shapes implemented and independently reviewed; fourteen focused tests passed at a prior checkpoint. | Modern and legacy protocol tests, official SDK tests and integrated solution checks passed. |
| Portable state and shortcuts | Portable startup no longer synchronizes host Send To links; foreign shortcut ownership protected. Scratch/sweeper containment implemented and independently reviewed with 42 focused tests; no real host-oldfiles deleted. | Scoped launch/portable-state evidence and independent review passed. Earlier normal-profile writes retain unknown attribution; external runtime/OS caches remain an explicit qualification caveat. |
| Packaging/release | Windows-only package/workflow helpers are implemented and independently reviewed, including numeric PAF version mapping, the pinned patched installer tool, provenance and safe publication retries. | Final five release assets, artifact/hash/notes checks, exact-head CI/PR merge, beta publication and downloaded byte verification. |

### Supplied References and Decisions

- User supplied [tty-file](https://github.com/piotrmurach/tty-file) and [zap](https://github.com/programmersd21/zap). README/license/selected code were reviewed. Preserve the C# implementation and its existing transaction modules; no Ruby/Go runtime or copied reference implementation is bundled. See [reference decisions](docs/REFERENCE-IDEAS.md).
- Docker use was authorized and an isolated Linux GUI/integration check passed before the Windows-only override. That evidence is historical, not a remaining release obligation.
- Keep modules canonical, public contracts additive, local optional engines explicit, and all private-input/cancellation/resource/recovery boundaries intact. No cloud reasoning or implicit model downloads.
- **Preference conflicts require solutions:** treat the user's preferences as design constraints. Create a scoped mitigation or original implementation when necessary to retain the requested capability; verify the actual behavior, failure modes and tradeoffs. Do not drop a feature merely because the first available implementation conflicts with a preference. Novelty alone is not proof of correctness or a reason to bypass safety, licensing or verification.
- **Explicit user decision: avoid Microsoft C++ runtime redistribution; create replacement engines when needed.** No such DLLs have been copied or bundled. The implemented design is an original, bounded managed CPU evaluator for the U2-Net ONNX operator subset, preserving the existing model SHA-256, CLI, preprocessing, cancellation and transactional output contracts. Windows.AI.MachineLearning was investigated but not adopted because telemetry control and supported model compatibility were not established. Native ONNX Runtime was used only as a test reference; managed numerical/alpha parity, performance observations, memory, malformed-model and self-contained packaging checks passed. No trained model weights ship, and general ONNX compatibility is not promised.

The implementation, exact-source CI, artifact verification and publication gates below are complete for the verified beta delivery above. Their pre-publication release steps are historical, not pending work.

### Pre-publication Resume State and Gates (Historical Snapshot)

- Original checkout: `C:/Users/Sean Shaffer/Repo/CtxDrop`; preserve its unrelated work. Active worktree: `C:/Users/Sean Shaffer/.codex/worktrees/ctxdrop-complete/CtxDrop`, branch `feature/complete-roadmap`.
- Read current source revision and exact-head gates from [PR #82](https://github.com/SeanShaffer88/CtxDrop/pull/82) before resuming. Main and pull-request CI plus explicit manual dispatch are retained; the temporary feature-branch push trigger was removed to avoid duplicate runs.
- Latest integrated main base: `8d86319bf98579879284fa44a4bbf94b4562d01b`. PR86–89 add first-drop previews/focus fixes, literal line filtering, image orientation and PDF form inventory. Preserve their behavior while retaining the requested full hierarchy, five-icon footer and exact targets. The approved operational specification and mockup are in the task's local `work/` and `outputs/` folders. PR90 adds context-sharing warnings and distinct page/form canary tests without changing extraction or machine contracts.
- Ownership: Implementer owns code/locales/focused tests and the layout gate. Controller owns release/tracker documentation and generated contract/coverage after the registry stabilizes. Auditor independently reviews stable changes and actual verification evidence. Coordinate the single build slot; never resolve conflicting files wholesale with ours/theirs.
- Latest CI-repair source passed **1,312 tests** under Arabic (Saudi Arabia) with two assigned logical CPUs, zero failures/skips/warnings. Four distinct TRX reports and four unique coverage reports were retained. Independent review approved Gregorian PDF/XMP preservation and the owned parent/child deadline fixture; the documented 300 ms test deadline and two-second post-arm cleanup bound remain unchanged. All latest code-head hosted gates passed, including tests, alternate-world, layout, reusable-module, installer-tool and packaging checks. Documentation-head checks and final release-artifact gates remain.
- Latest reconciled product source passed **1,304 tests**, zero failures/skips, with coverage from all four projects. Independent review approved the 44-file source freeze after PDF visibility, alias-state and focus-test corrections. The fixed-preview native layout and visible PDF/PNG checks passed. Patched installer source/tool reviews and packed consumers passed. Final release packages, documentation-head CI and publication remain separate gates.
- Previous merged checkpoint passed **1,264 tests**, zero failures/skips, with coverage from all four test projects. Its theme/menu/file-management changes were independently reviewed. This is evidence for that checkpoint, not the pending newer-main integration.
- The managed background-removal replacement passed 37 unit tests, scalar fallback, actual U2netp numerical/alpha parity, cancellation, repeated inference, independent packed consumption and self-contained Windows execution. Independent source/PE audit found no shipped ONNX Runtime or VC140 dependency. Models remain separately supplied and hash-verified.
- Actual native checks passed: five-icon footer, all five Properties hashes, default Move locations, hide/save/reopen, complete Add Location flow, custom destination Move with source hash preservation, readable favorite rows and clean close. Real OS recycle/restore preserved original name/path/content; an earlier owned fixture's current location remains unverified. Never enumerate unrelated trash or claim that fixture recovered.
- Owned Explorer checks resolved exact PDF/TXT files with the same visible base name and rejected blank space despite retained selection. Native hook lifecycle/anchor and Ctrl-wheel bounds/persistence checks passed. Physical held-key click, Desktop behavior and physical monitor/DPI transitions remain unqualified.
- Test markers isolate current test outputs from normal state. Earlier normal-profile writes are not reconstructed; a later timestamp observation also has unknown attribution. No normal-profile contents were read/reset. Retain this uncertainty in local evidence; do not claim universal footprint isolation.
- User-facing reports/mockups: `C:/Users/Sean Shaffer/Documents/Codex/2026-12-10/c-users-sean-shaffer-repo-ctxdrop/outputs`; intermediate evidence: adjacent `work/`. These are local evidence locations, not runtime dependencies.
- Follow-up manual qualification: physical held-key click and Desktop behavior; physical monitor/DPI transitions; Narrator listening; OneDrive placeholders; unusually slow LibreOffice; real-camera metadata; and installer lifecycle. Existing cross-volume, large-file dialog cancellation, unknown normal-profile attribution and unresolved owned-fixture limits remain unchanged. No Linux/macOS release gate remains.
- Unperformed real-world checks remain explicit: OneDrive placeholders, unusually slow LibreOffice, real-camera metadata, Narrator listening, physical gesture/display transitions and installer lifecycle are not proven by mocks, screenshots or static checks.
- Every progress update includes estimated percentage and remaining ETA. Report 100% only after requested work and applicable verification are complete. Recheck actual source/HEAD and tracker on resume.

## Windows glass appearance

- **Glass (Windows) — implemented:** New profiles use Windows light/dark colors and accent with native glass around solid content. Existing saved themes and custom accents remain unchanged. Background Opacity controls the glass tint from 40–95% (default 80%); the saved whole-tile opacity stays separate. Windows transparency off, high contrast, unsupported systems and native failures use a solid fallback. High contrast uses Windows colors. Project mockups and an owned native composition proof guide the implementation.

## Compact Settings navigation

- **Implemented and locally verified:** Six icon-and-text sidebar pages separate Appearance, Drop Box, Shortcuts, Tools, Files and Updates. Appearance keeps separate Menus & Windows and Drop Box Theme pickers with one shared live preview. Outlined groups and measured compact subpages keep controls and Close reachable without a main scrollbar. Existing immediate-save behavior, hover rollback, cached FFmpeg discovery and click-only actions remain in place. A native matrix covered ten locales, 784×500 and 784×430 windows, and long status text at DPI 96 without clipping or navigation writes. Physical DPI/monitor transitions and screen-reader announcements remain separate checks.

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

## First-drop experience

- The first view retains every applicable category in the cascading tree. Favorites and recent use mark their existing leaves. Search preserves category paths; optional-tool actions stay visible but disabled with a reason. This supersedes the earlier three-action/All-actions presentation.
- The menu shows the effect before an action runs. For outputs that the planner can name, the menu shows an example. The preview does not write a file or reserve a name.
- Still to check with real Narrator: choose files, move to an action, check its effect and output, and run or cancel. Listen for the file name or count and one result announcement.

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
`tier: "ocr"`. Work that remains in B: PDF tables and form fields in context objects. A separate List PDF form fields action already exports form structure through PdfPig, without answers, audio transcripts (they need whisper.cpp; see the decisions), segments at silence, and key frames of video with OCR. Audio and video files, and `.srt` and `.vtt` files, already give their details, chapters and subtitle cues, cited by time.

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
that runs them. See [generated coverage](docs/COVERAGE.md) for the current registered action count. This section lists **only what is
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
| Lines | sort A–Z/Z–A, reverse, shuffle, remove duplicates, trim, remove empty lines, number, keep or remove lines that contain text | sort by length; keep or remove lines that match a pattern |
| Formatting | 8 cases (upper … kebab), strip HTML, LF/CRLF, UTF-8 | make white space the same, wrap or unwrap at N characters, add a prefix/suffix to each line, strip Markdown |
| Analysis | word/line count, compare two texts, extract emails/URLs/IPs/numbers | reading time and top words in the count, regex find and replace |
| Encoders and data | Base64, hex, URL encode/decode; JSON pretty/minify; CSV ↔ JSON | YAML and XML pretty/minify; CSV/JSON → Markdown table |
| Images | resize, fit, square, trim borders, rotate 90°/180°, flip horizontally/vertically, gray, invert, watermark text, JPG/PNG/WEBP/AVIF/ICO, compress, compress to a size, strip metadata | crop to 16:9, 9:16, 4:3; sepia, blur, sharpen; brightness/contrast/saturation; logo watermark; main colors as hex codes; photo details (camera, lens, date) |
| PDFs | merge, extract pages, split, render to images, to text, OCR, compress, images → PDF, export form layout | delete, change the sequence of and rotate pages; extract embedded images; flatten forms; add/remove a password; edit title/author; watermark |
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
