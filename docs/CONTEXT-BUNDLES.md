# Context bundles

The **Extract a context bundle…** action reads a drop into one local JSON file. The CLI and MCP expose the same operation. CtxDrop does not send file content to a cloud service.

```powershell
CtxDrop.exe context --json C:\work\notes.md C:\work\table.csv > bundle.json
CtxDrop.exe search C:\work\bundle.json "release date"
CtxDrop.exe schema Contacts C:\work\bundle.json
CtxDrop.exe schema "Action items"
```

`context` and `bundle` are aliases. A bundle uses `ctxdrop.bundle/1`. Each file has a logical path and its existing `ctxdrop.context/1` object. Its SHA-256 identifies the parsed bytes. Each chunk retains its original location. A search result combines the file id, logical path, chunk id and location; chunk ids alone are not unique across files.

New extraction uses stable local snapshots. The original file is opened for read sharing while CtxDrop copies it. The hash and parser then read the frozen copy. An input that cannot be copied within the limit becomes a file error. Errors in one file do not discard successfully read files. `ok` means that at least one context object was produced; inspect `files`, `problems`, `truncated` and each object's notes before treating a bundle as complete.

## Extra extractors

- CSV, JSON arrays, Excel and OpenDocument sheets add column profiles: inferred type, empty count, numeric range and numeric outlier count. Types use invariant numbers and ISO dates. Outliers use Tukey's 1.5-IQR rule with linear quantiles. The first nonempty sheet row is treated as column names. Empty physical rows are not inferred. Structured sheet cell arrays preserve literal pipe characters.
- Parquet uses the pinned managed Parquet.Net reader. Flat strings, numbers, booleans and dates are supported. Nested, repeated and binary columns can fail explicitly. Limits include 100,000 rows, 256 columns, two million cells, 64 MiB of declared decoded column data and 16 MiB of decoded value characters.
- Code adds language, line-based outlines, imports, route patterns and configuration keys. These are heuristics, not a syntax tree or a package resolver. Raw code chunks remain available. A line longer than 20,000 characters is omitted from heuristic analysis.

For a separate structure-only report, choose **Save code structure** in the Text menu, run `CtxDrop.exe run text.code.structure --json <source.py>`, or pass the same action ID to MCP. This action does not compile, run, import, or resolve the code. It writes a separate, non-overwriting JSON report containing probable declaration identifiers and line numbers for declarations, imports, and route hints. It omits source lines and route arguments, but the reported identifiers may still be confidential.

The action handles selected common source extensions in UTF-8 or BOM-marked UTF-16, with limits of 256 KiB per file, 32 files per selection, and 1,000 hints per report. It marks results truncated when the hint limit is hit or long lines are skipped. Menu discovery uses bounded header evidence; execution rejects unsupported encoding and binary content across the whole file. The line patterns can miss multiline syntax or treat text in a comment or string as a match. This is not a syntax checker or a dependency map.
- PDF layout uses PdfPig for page text, candidate table rows, literal form values and review notes. Table detection groups baselines and large horizontal gaps. It does not guarantee semantic table reconstruction. Repeated paragraph headers and footers are removed. Pages without text use the existing optional Poppler/Tesseract OCR path. PDFs are limited to 64 MiB, 500 pages and 100,000 parsed glyphs on a page. Review-note limits also apply.
- RTF and structured HTML use optional local Pandoc in sandbox mode. Without Pandoc, HTML retains plain text with a note; RTF reports the missing tool. Pandoc citations name the normalized paragraph sequence, not source line numbers.

The existing `ctxdrop_extract_context` MCP tool and original `ExtractAsync` API keep their previous default tiers. Enhanced bundles use the new extractors. Schema fields and action ids remain compatible; new chunk types, tiers and optional `cells` arrays are additive.

## Optional media tiers

Every expensive media tier is off by default. Enable only the work you need:

```powershell
CtxDrop.exe context --set silence=true C:\work\recording.wav
CtxDrop.exe context --set speech=true --set model=C:\models\ggml-tiny.en.bin --set language=en C:\work\recording.wav
CtxDrop.exe context --set video_frames=true --set frame_ocr=true C:\work\clip.mp4
```

Set `dependencyPaths.whisper` in `config.json` to a local `whisper-cli` executable. Speech also requires an explicit absolute model path and FFmpeg. CtxDrop prepares a 16 kHz mono WAV, runs one CPU thread at temperature zero with no fallback, and reads timestamped transcript JSON. The model SHA-256 and language are recorded in notes. Engine/model changes can change results; these settings do not promise identical speech recognition across all machines. There are no model downloads.

Silence uses FFmpeg's -30 dB threshold and a minimum of 0.5 seconds. Key frames use the first frame and scene changes at the selected threshold, default 0.3. The default is at most 20 frames; the hard ceiling is 100. Both image axes are bounded. The axis limit also keeps the whole requested frame set within a 20 million pixel budget. Encoded frame images must total at most 32 MiB before hashing or OCR. Missing timestamps are reported and those frames are skipped. Frame hashes identify temporary PNGs; image files are removed after extraction. Frame OCR uses optional local Tesseract and includes the frame time and pixel box.

Public options are `speech`, `silence`, `video_frames`, `frame_ocr`, `recurse_archives`, `model`, `language`, `max_frames` and `scene_threshold`. Boolean values must be `true` or `false`. Frame OCR requires frame extraction.

## Archives and limits

Without `recurse_archives=true`, archives remain inventories. Recursive bundles use one shared budget: depth 3, 1,000 entries, 32 MiB per decoded entry and 256 MiB of budgeted source/decoded bytes. Programmatic options have hard ceilings. Protected files, links, reparse entries, traversal names, alternate streams and suspicious compression ratios are skipped. CtxDrop copies entries to generated names in an owned staging directory; it never writes an archive path directly to disk. Nested archives consume the same budget. Decoded entry bytes are charged once, including bytes read before a refusal.

All bundle text is capped at 32 MiB. Before returning a bundle, its indented encoded JSON is counted against 64 MiB, including escaped characters and structured cells. An oversized bundle fails with an instruction to select fewer or smaller files. The counting sink bounds encoded output, not peak allocations inside the JSON writer. Search reads at most 100,000 chunks, supports literal terms, and returns at most 100 hits with 500-character snippets. CLI/MCP default to 20 hits. Projection returns at most 1,000 items. Citation locations accept only bounded known scalar fields and pixel boxes. Unknown or nested location payloads are rejected before copying.

External context processes have separate wall deadlines, stall detection and bounded decoded output/line lengths. Cancellation stops the owned process and pipe reads, including a pipe left open after the immediate parent exits. These are process-operation limits, not a sandbox. In-process PDF and Parquet parser work can allocate or run before caller checks execute; compressed input limits and declared metadata do not establish hostile-file containment. Abrupt Unix host termination also needs separate descendant-cleanup qualification.

Portable operation stages snapshots, frames, speech audio and archive children under the portable state directory's `temp` folder. Each operation removes its own unique directory on success, refusal or cancellation. A cleanup failure is logged; it is not reported as proof of a clean footprint.

## Search and output schemas

Drop a saved bundle and choose **Extract → Context → Search context bundle** or **Export context schema**. Search uses literal terms and a result limit from 1 to 100, defaulting to 20. Schema choices are the four names below. Both actions save a new JSON file through the usual output transaction. Menu and runner recognition use the same first 512 bytes of UTF-8 JSON and require the root `schema` field; canonical exported bundles place it first. A schema field beyond that bounded prefix is not recognized as a bundle action. Execution reads at most 64 MiB, parses the complete JSON and validates the root schema and files array before searching or projecting.

MCP tools are `ctxdrop_bundle_context`, `ctxdrop_search_context` and `ctxdrop_context_schema`. Bundle creation accepts `paths` and optional `params`; search accepts an absolute `bundle_path` and literal `query`; schemas accept `name` and optional `bundle_path`.

Named JSON Schemas are **Contacts**, **Action items**, **Line items** and **Risks**. Deterministic projection fills literal emails, URLs, table rows and form values with citations. It does not infer owners, dates, quantities, risk severity or summaries. Reasoning fields remain empty and `needs_reasoning` is true. Your AI tool supplies those fields from the cited source material.

## Source and execution evidence

- PdfPig 0.1.16: [forms API](https://github.com/UglyToad/PdfPig/wiki/Forms-%28AcroForms%29), [pinned source](https://github.com/UglyToad/PdfPig/tree/v0.1.16).
- Parquet.Net 6.1.0: [official package and license metadata](https://www.nuget.org/packages/Parquet.Net/6.1.0). Public APIs were checked against the package's net10.0 XML documentation and a real generated nullable-column fixture.
- whisper.cpp: [official CLI](https://github.com/ggml-org/whisper.cpp/tree/v1.9.6/examples/cli). A locally compiled 1.9.6 CPU build and a separately verified tiny.en model transcribed an original generated speech fixture into timestamped chunks.
- FFmpeg 9.1 and installed Tesseract produced scene timestamps and OCR text from an original synthetic two-scene video. These checks establish those selected engine paths, not every engine, model, language or platform combination.

## Inspect a Parquet file without extracting rows

Choose **Inspect → Inspect Parquet schema and row counts**, or run
`CtxDrop.exe run data.parquet.inspect --json <file.parquet>`. MCP clients can
discover it with `ctxdrop_list_actions` and run it with `ctxdrop_run_action`.
It creates a separate `_parquet_metadata.json` report without changing the input.

The report lists column paths, physical types, repetition, and the declared
row and row-group counts. CtxDrop checks that the row-group counts add up to
the total in the [Parquet file footer](https://parquet.apache.org/docs/file-format/).
It does not read data pages or export row values, column statistics,
or custom metadata. It does not establish that data pages are intact.
Use a local, readable `.parquet` file with a plain footer, no more than 64 MiB
for the file and 1 MiB for the footer. Review column names before sharing the report.
