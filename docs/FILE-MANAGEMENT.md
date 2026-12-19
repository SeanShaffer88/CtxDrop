# File Management

The native Windows menu has five icon-only footer buttons: Copy, Move, Rename, Properties and Delete. Tooltips and accessible names identify them. Keyboard hints are removed from the menu, running and result footers. Unavailable or busy controls are disabled.

Copy places the selected files on the Windows file clipboard. Copy Path remains a separate File action. Rename uses the existing reviewed job and backup pipeline. No clipboard access is used to discover a clicked file.

## Move Locations

Move offers available Desktop, Documents, Downloads, Pictures, Music and Videos locations through Windows known-folder APIs. Manage Locations can hide individual defaults and add or remove custom favorites. Removing a favorite never removes its folder. Choose Folder and Manage Locations remain available. Validated IDs, labels and absolute paths are saved in the normal or portable settings boundary, with at most 128 custom favorites.

The review shows the exact selected sources and destinations. The service preflights the whole plan, rejects aliases and existing destinations, and never overwrites. Windows renames and cleanup use verified file handles. Cross-volume work copies into an owned partial file, flushes and verifies its hash, commits the new destination, then removes the source. Partial failures report retained stage paths. Cancellation stops further work; a completed file stays completed. These actions do not recursively move directories. A completed toolbar Move does not create an Undo backup. To move it back, use a new reviewed Move. Recycle Bin Restore and the Undo backups for catalog actions are separate.

### Cross-volume Windows Move

A copy fallback is used only when Windows reports that the handle rename crosses a volume. It verifies the ordinary data stream and preserves the source's last-write timestamp on the private destination file before commit. CtxDrop refuses to copy or remove a source if it sees an extra data stream or cannot verify the stream list. If an extra stream appears after the copy commits but before source removal, CtxDrop retains the source and reports the remaining copy. This is not a complete audit of metadata such as access permissions or extended attributes, and it does not guarantee against changes by another process after the final source check.

A completed toolbar Move still has no Undo backup. Recycle Bin Restore, action backups, and rollback during a failed Move are separate.

## Properties and Delete

Properties pages through the selection and hashes only the current file. SHA-256, SHA-512, SHA-1, MD5 and CRC-32 share one bounded streaming pass. Page changes and closing cancel the work; observed source changes discard the result.

Delete requires an exact-file review with Cancel selected by default. It uses Windows Recycle Bin operations without a permanent-delete fallback or a staging rename that changes normal restore metadata. Shell recycling and restore are OS-managed path operations; they are not handle-atomic guarantees. An in-flight synchronous Shell call cannot be forcibly interrupted safely. Cancellation is checked at operation and callback boundaries.

The reusable `FileManagement` service and `IFileManagementPlatform` contract live in the canonical Runtime sources. Importing them starts no background work. The Windows UI owns confirmation, clipboard access, dialogs and scheduling. Repository MIT licensing applies; no third-party file-operation implementation is copied.

## Inspect Shortcuts

Choose **Inspect internet shortcut** for a local .url or **Inspect Windows shortcut** for a local .lnk. The action saves a new JSON report and leaves the shortcut unchanged. The same actions are available in the CLI and MCP as file.url.metadata and file.lnk.metadata.

- The .url reader accepts up to 4 KiB in UTF-8 (with or without a BOM) or BOM-marked UTF-16. It requires one URL field in the InternetShortcut section. It reports a known scheme or "other", not the URL, host, path, credentials, query, fragment, or icon.
- The .lnk reader checks the first 76 bytes against [Microsoft's ShellLinkHeader layout](https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-shllink/c3376b21-0931-45e4-b2fc-a48ac0e60d15) and reports stored flags, attributes, a size hint, and a window setting. It does not validate the body or report target paths, arguments, or icons.
- Neither action opens, resolves, or contacts a target. A report is not a claim that a shortcut is safe or functional.

## Inspect Fonts

Choose **Inspect font** for an ordinary local .ttf or .otf, or run
`CtxDrop.exe run file.font.metadata --json <font.ttf>`. The MCP action uses the same
ID. CtxDrop writes a separate JSON report with the family and style fields it finds.
It reads stored Unicode names only and prefers typographic names when available.
It does not install, render, or verify the font, and does not report licensing,
vendor, URLs, glyph data, or variable-font axes.

The reader accepts standalone TrueType and OpenType up to 64 MiB with a bounded
name table (64 KiB), at most 32 selected files. Font collections, WOFF, fonts with
only legacy non-Unicode names, and paths that traverse mapped network drives or
reparse points are not supported.

## Proposed: Undo a completed toolbar Move

This is a design, not a supported feature. It does not use the Recycle Bin or the catalog action backup store.

1. Before staging the original, save a durable, per-file receipt in local application data. Record the original path and its parent identity, the native source identity, the chosen destination, a byte hash, and the metadata that must survive a round trip (such as attributes, timestamps, streams and permissions). After destination verification, record its **new** volume/file identity and fingerprint. Cross-volume copying can change identities; a matching path alone is not evidence. Do not offer Undo for a file whose metadata cannot be retained or honestly verified.
2. Offer Undo only for a verified, journaled completion. First show the exact paths and affected files, then ask for confirmation. Reopen the destination and original parent by verified identity and compare the hash and metadata. Refuse an occupied original name, a missing or changed destination, a changed parent, a volume change, inaccessible storage, or unsupported metadata. Do not overwrite or silently pick a different name.
3. On the same volume, rename by verified handle without replacement. Across volumes, stage a private copy beside the original path, flush it and verify bytes and metadata, then commit without replacement. Remove the current destination only after the new original verifies and its exact prior identity still matches. Report the retained copy or stage on failure.
4. Journal intent and outcomes: **prepared → destination verified → source removal pending → moved → undo pending → original verified → destination removal pending → undone**. Record conflicts or interruption separately. If a staged copy and original both exist at restart, show both locations; never guess which is newer or remove an ambiguous copy automatically. Check the exact identities and bytes before allowing a reviewed retry. Never count a partial or canceled row as undone.
5. Give completed receipts a visible retention limit and private local storage. Do not silently purge receipts for incomplete moves or undos. If retaining incomplete receipts hits a limit, stop offering new protected moves and explain how to review the held items. Existing Moves with no receipts are not retroactively undoable.

Qualification must cover collisions, changed bytes with the same size and time, rebound identities, metadata replay including streams and permissions, locked files, exhausted space, an offline volume, cancellation at each stage, and interruption around every journal/commit boundary on two real volumes. Test restart recovery with owned copies only.
