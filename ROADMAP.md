# Roadmap

What's next for CtxDrop, roughly in priority order. Finished work moves to the [changelog](CHANGELOG.md).

## Next

- **Photo details in more formats**: date taken and camera are kept in JPG and TIFF results only. Carry them into PNG (`eXIf`) and WebP too, and read them from HEIC/AVIF photos, which are decoded by FFmpeg.

## Platform and packs

- **Action packs as separate assemblies**: done for third-party packs - assemblies in
  the pack folder load through the `ICtxDropPack` contract and add external-CLI
  actions (see docs/PACKS.md). The built-in packs still ship in the one executable;
  splitting them out is possible now that the contract exists, but not planned.
- **Linux / macOS**: Core and the catalog are OS-agnostic; a port is a new
  `IPlatformServices` implementation (trash, reveal, shell integration) plus a UI.
  No date is promised.

## Later

- **Large text files**: stream line-based text actions (line endings, encoding, sort, count) so they aren't limited to 64 MB.
- **Big images in batches**: shrink images while loading for **Combine images** and **Images to PDF**, so many large photos don't need their full size in memory at once.

## Still to check by hand

These changes are covered by tests but haven't been tried in these real situations:

- Dropping a real OneDrive online-only file (tests set the Offline attribute instead).
- A LibreOffice conversion that runs into its time limit.
- **Find duplicates** timing on a large real folder.
- The "This change isn't saved" notice on the drop target, shown on screen (the CLI side was checked).
- Photo details carried over from real camera and phone JPEGs, checked in Windows' file properties (tests use a generated photo).
- A full release build since the MCP Registry `server.json` was removed from packaging.
