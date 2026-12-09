# Roadmap

What's next for CtxDrop, roughly in priority order. Finished work moves to the [changelog](CHANGELOG.md).

## Next

- **Safety foundation (v0.8.0)**: every action that changes, replaces, or removes a
  file becomes recoverable, and every run proves its work before it is called done.
  - *Pre-flight checks* before any action touches a file: the file really is the
    type it claims, the required tool is present, and there is room for the output.
    A failed check stops the run with a plain-English reason; nothing is half-done.
  - *Verify-after-write*: every output is proven (opens, decodes, or parses, as the
    type calls for) before success is declared. A bad result is quarantined, never
    left looking finished, and the original stays untouched until the result passes.
  - *Undo everywhere it is possible*, backed by a backup store the user manages:
    the user can see the backup list, restore from it, and delete backups, with
    sensible location and retention controls — not a hidden store only the app
    touches. One "undo that batch" restores everything a run changed.
- **Major-type depth (v0.8.0)**: full coverage of the major file types in audio,
  video, documents, photos, PDF, and the other major categories — depth and safety
  per type over exotic-type breadth, each tool as comprehensive, capable, robust,
  reliable, idiot-proof, and fail-safe as it can be made.

## Platform and packs

- **Action packs as separate assemblies**: done for third-party packs - assemblies in
  the pack folder load through the `ICtxDropPack` contract and add external-CLI
  actions (see docs/PACKS.md). The built-in packs still ship in the one executable;
  splitting them out is possible now that the contract exists, but not planned.
- **Linux / macOS**: Core and the catalog are OS-agnostic; a port is a new
  `IPlatformServices` implementation (trash, reveal, shell integration) plus a UI.
  No date is promised.

## Later

## Still to check by hand

These changes are covered by tests but haven't been tried in these real situations:

- Dropping a real OneDrive online-only file (tests set the Offline attribute instead).
- A LibreOffice conversion that runs into its time limit.
- **Find duplicates** timing on a large real folder.
- The "This change isn't saved" notice on the drop target, shown on screen (the CLI side was checked).
- Photo details carried over from real camera and phone JPEGs, checked in Windows' file properties (tests use a generated photo).
- A full release build since the MCP Registry `server.json` was removed from packaging.
