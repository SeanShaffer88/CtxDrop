# Developer notes

## December 13, 2026: shorter workflows from user feedback

- [The image size request](https://github.com/microsoft/PowerToys/issues/30883) and [the video size request](https://github.com/HandBrake/HandBrake/issues/4622) were discovery signals, not CtxDrop usage data. Reuse the existing fit actions. Keep their binary units and public parameter names. Confirm the final bytes even on the unchanged-image copy path. Search finds an action; it must not start a job or silently choose a limit.
- [Mixed batch reports](https://github.com/HandBrake/HandBrake/issues/7287) and [requests to select converted files](https://github.com/Tichau/FileConverter/issues/441) support changes to the result menu, not a new queue or shelf. Retry only proven failed per-file rows whose size, date, and output route still match. Refuse unknown routing; do not choose another output folder on retry. Recheck completed paths before copy or drag. These checks are not a content hash or a lock on what a separate app later opens.
- Take only explicit text input. Use typed Windows clipboard formats for text and web links. Decline text the source marks private. Treat URLs as text and do not open them. Reuse the ordinary clipboard so CtxDrop works alongside [TrayVault](https://github.com/SeanShaffer88/TrayVault/blob/6861f53c9cc0e50b131d7cd0b347a79087320fb4/docs/technical/clipboard-capture.md) without a dependency or another clipboard listener. No text goes to a file unless the user chooses Save. Live browser-drag, external drop targets, and Narrator need separate checks.

## December 13, 2026: Drop Gate artwork

- Keep the two faces in `src/CtxDrop/Assets/DropGate.svg` as the source for the drop-box mark, icon, and banner geometry. The drop box paints the two faces with the theme's existing foreground color. Keep the cut-out transparent and leave the elevated warning glyph alone.
- Run `tools/make-icon.ps1` with Inkscape to update the seven ICO frames and the matching PortableApps 128 px PNG. The build reads the 16 and 32 px menu PNGs from the ICO. The launcher and outer installer use that same icon; do not copy a stale ICO into the PortableApps tree.
- Export the README banner at 1072 × 312 to PNG. Export the PortableApps sidebar at 328 × 628, then save it as a 24-bit uncompressed BMP. The packaging proof reads the compiled installer back to check its bitmap and icon. Inkscape is not a runtime or release-build dependency.

## December 13, 2026: save one original without Undo

- Only offer Save a copy for batches with exactly one saved original. Normal output-only entries and multi-file backups keep their existing actions.
- Keep the save path separate from Restore. Read the recorded ordinary file directly in the batch's files directory. Copy it to an exclusively created partial file beside the requested destination, which keeps final publication on the same volume. Allow empty files and publish with overwrite disabled. Use the Windows file copy so NTFS download marks survive; hold the copy if a recorded mark cannot be preserved.
- Do not trust a successful name check to reserve the path. The test that occupies the destination during copying must still keep the intervening file. A blocked or canceled save leaves the original, output, backup and journal alone. This does not verify backup contents or change Undo behavior.

## December 13, 2026: unavailable Undo backups

- Check every recorded backup copy before restoring originals. If a copy cannot be opened, do not touch originals, outputs, or the journal. If a later copy fails, do not delete outputs or mark the batch undone. Earlier originals may already have been restored in that case; this is not an atomic rollback.
- Do not convert a missing copy to an informational line and continue. Rename moves the original, so its output can be the only remaining copy. Test a real Rename with a missing or locked backup, then restore the backup and retry.
- Both CLI aliases return exit 1 and JSON code `restore_blocked` when a required original cannot be restored. The MCP tool returns the same code with `isError: true`. The Backups window shows the error and keeps the batch available. Keep successful response shapes unchanged.
- This does not protect against later edits at an original path or prove the contents of a readable backup are valid. Keep that work separate.

## December 12, 2026: first drop, line filter, and image orientation

- [First-drop menu (#86)](https://github.com/SeanShaffer88/CtxDrop/pull/86): keep the full list available. Do not put disruptive actions in defaults, and do not treat partial Poppler as ready. The output preview uses the job's filename rules without reserving a path or creating a folder. Treat Enter as activation of the focused control before considering a highlighted action.
- [Line filter (#87)](https://github.com/SeanShaffer88/CtxDrop/pull/87): a blank search is a safe skip. Do not choose arbitrary default text. Match with ordinal comparisons so the action agrees across UI languages. It processes plain lines, not JSON or CSV structure. Do not claim the resulting content is valid for the original type. Empty output is intentionally not committed. The global default-parameter checks and machine contract snapshot are required whenever an action is added.
- [Image orientation (#88)](https://github.com/SeanShaffer88/CtxDrop/pull/88): reuse the still-image decoder, encoder and output planner. Keep the previous IDs and filenames stable. Tests use an asymmetric transparent PNG and check that an existing output is not overwritten. The two new actions use numbered copies when a name is taken.
- Each of the three changes passed the verified four hosted gates: Windows tests, alternate cultures/time zone, UI automation layout, and the package build. The combined local solution at #88 passed 1,050 tests. The hosted keyboard check is not a recording of Narrator's speech.
- The broad portable/context draft (#82) is independent. Preserve local work. When splitting that draft, reconcile its line-filter counterpart with `text.filterlines` instead of presenting two versions of the same action.
- [PDF form fields (#89)](https://github.com/SeanShaffer88/CtxDrop/pull/89): keep field inventory separate from the default context object. Do not emit answers, widget actions, signatures or hidden fields. Fields without a page reference have a null page rather than an invented citation. The parser depth and exporter size and traversal limits apply before output. Scanned forms and XFA are not supported. The Windows fixture verifies a visible required field, excluded hidden and password fields, no answer values and unchanged input. The combined local suite passed 1,054 tests and all four hosted checks passed.

## December 12, 2026: PDF export boundaries

- [Export clarity (#90)](https://github.com/SeanShaffer88/CtxDrop/pull/90) changes the menu hints and MCP tool description, not extraction or machine contracts. The tested [candidate](https://github.com/SeanShaffer88/CtxDrop/commit/ace6b1cb3f48e54270c744c944b1465d668127eb) and merged tree match. All 1,054 local Windows tests and all four hosted gates passed, including UI automation and the portable installer build.
- Test field contents and ordinary page text with different markers. The real Windows CLI omitted both from the field list and preserved the original SHA-256. The fixture has readable page text; the test checks it is still available for page chunks. This is not a Poppler or OCR redaction test. Text from a flattened answer can legitimately appear in a context export.
- Keep the broad roadmap branch separate. During reconciliation, keep `text.filterlines`, `image.rot180` and `image.flipv` usable in saved chains and via CLI/MCP. Avoid duplicate actions with the same result. Do not replace the names-only form listing with a value-bearing reader. Run the same marker and first-drop keyboard checks against the final packaged candidate.

## December 12, 2026: release draft visibility

- Promotion [run 49019333271](https://github.com/SeanShaffer88/CtxDrop/actions/runs/49019333271) found the verified stage, then stopped at draft discovery. GitHub accepted the draft before its release list showed it.
- Make only one create request. Keep its release ID. Wait for the same draft and revision to appear in the list before uploading files. Stop on a conflicting or duplicate result. Rerun the failed job to resume a matching draft. A rerun does not create a draft if GitHub still cannot show it.
- If GitHub does not return a clear result, check the existing draft before starting a new promotion. Do not delete the draft, move the tag, or rebuild the staged files to fix a listing delay.
