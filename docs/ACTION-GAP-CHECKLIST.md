# CtxDrop action-gap checklist

Source: desktop action audit, 2026-12-19. The action count is not a coverage goal. An engine or CLI route is not equivalent to an obvious desktop action. "Existing" is based on registry/code evidence, not a claim that every required tool is installed on every machine.

| User-reported gap | Source finding / next acceptance check |
|---|---|
| Empty Explorer space and Desktop | Shipped in 1.6.0. The background target does not reuse a previous file selection. Qualification of physical mixed-DPI and held-click gestures stays separate. |
| Clipboard | Shipped an explicit Paste workflow in 1.6.0. Opening the menu does not read the clipboard. Verify actual clipboard file, image and text types separately from shortcut discovery. |
| Content checks | Menu evidence already checks bounded content for several categories, including real PDF, Office, bundle and checksum inputs. Extend by format, with malformed and wrong-extension fixtures. Never hydrate cloud files. |
| Scanned PDF | The Windows menu can suggest manual OCR when a bounded [PDF evidence check](PDF-SCAN-EVIDENCE.md) confirms an image-only layout. Mixed, unknown, or unsupported PDFs do not get a recommendation. |
| LNK, URL, MSI, fonts, drives | CtxDrop can report bounded local .lnk and .url metadata without opening or resolving targets. MSI inspection reports codes, version, and language without installation. Windows can report the family and style of a selected local TTF or OTF without rendering or installing it. The CLI now reads filesystem and space totals for one explicit fixed-drive root without scanning files, loading settings, or saving a report. A desktop drive workflow remains open. Do not install packages or fonts, or traverse a drive by default. |
| KEY | No route verified. Identify actual Keynote packages before offering preview/export; don't claim support for arbitrary .key inputs. |
| Parquet and code | CtxDrop has a bounded Inspector for Parquet footer metadata without reading rows. Save code structure now writes bounded heuristic declaration identifiers and import/route line numbers as JSON through desktop, CLI, and MCP. It does not execute code, resolve dependencies, or include source bodies or import/route literals. |
| SVG | Optional SVG to PNG through ImageMagick exists. Check dependency visibility on the installed selection and reject unsafe remote/external references before broadening. |
| Ebooks | Calibre inputs include EPUB/AZW3 for ebook conversion. Verify the installed menu and cover/metadata routes before adding formats. |
| SQLite outputs | SQLite already is an output of several CSV/TSV/JSON/JSONL/YAML table routes. SQLite source inspection/exports and XLSX to SQLite shipped in 1.5.0. Audit whether a separate .db filename option is useful; it is the same SQLite format. |
| SRT/VTT convert and shift | The separate native SRT/WebVTT text actions, shift and retime remain available. The FFmpeg-backed `sub.convert` is disabled until safe output publication is qualified. Test the visible choices on a subtitle drop. |
| PDF to DOCX/HTML | Offline HTML and DOCX extraction supports searchable text layers. It does not preserve layout, images, or formatting; scanned PDFs still need explicit OCR. |
| JSON/YAML to INI; JSON to TOML | Added: INI supports global fields and one level of sections, or CtxDrop's INI import shape. TOML requires an object and rejects null and out-of-range integers. |
| Markdown to DOCX/HTML/PDF | Optional DOCX and HTML through Pandoc exist. PDF was not verified. Prefer a safe render that blocks external loads; report needed tool when missing. |
| Audio/video transcript; video frame OCR | Local audio and video can produce a distinct plain-text transcript with whisper.cpp, a model, and FFmpeg. On Windows, the direct frame OCR action accepts one local MP4 up to 256 MiB and reads one selected frame using FFmpeg and Tesseract with English data. Broader formats and multiple-frame OCR are not part of this action. |
| Make 7Z | Existing 7-Zip action now appears under File to Compress and can show the missing-tool reason. |
| Make TAR.BZ2/TAR.XZ; archive conversion, add and repair | Added TAR.BZ2/TAR.XZ writing with local 7-Zip, also readable for Context. Uncompressed USTAR can convert to ZIP without disk extraction. One bounded ordinary ZIP can now convert to a new uncompressed USTAR without loose extraction. Other archive conversions, adding to an archive, and repair remain open. Do not edit source archives in place or claim damaged data can always be recovered. |
| Batch convert, resize and pattern rename | Per-file actions can already consume multiple matching inputs. A named batch workflow needs a summary of targets, destinations, name collisions and skipped files. Check rename preview and rollback before broadening. |
| Folder bundle, list and ZIP report | Context tooling expands folders for extraction, and ZIP/manifest actions exist. Verify an explicit folder workflow with relative paths, empty directories, link exclusions and a report. |
| Encrypt/decrypt | PDF password actions exist. A file-level password/encryption workflow is separate; use a reviewed existing format/library and require the user's password. |
| Open With | Existing for one output; added for a single readable local input. Opens the Windows app chooser and does not participate in headless batch/MCP. |
| Find unwanted files | The Windows CLI adds a bounded folder inventory with temporary-name hints and an optional JSON report. It does not decide which files to delete. The Windows tray offers Inspect folder for read-only review of one explicitly chosen folder. It lists relative names, possible temporary files, skipped entries and scan limits. The Desktop view does not export, delete or change entries. |

The release gate is separate: packaged Windows/MCP proof and exact installer lifecycle checks still apply.
