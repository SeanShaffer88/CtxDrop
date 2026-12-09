# Roadmap

What's next for CtxDrop, roughly in priority order. Finished work moves to the [changelog](CHANGELOG.md).

## Next

The safety foundation shipped in v0.8.0: pre-flight checks before any action
touches a file, verify-after-write for every output, and undo backed by a backup
store the user manages. Major-type depth shipped across v0.8.0–v0.12.0. The
catalog now holds 122 actions.

Work in flight:

- **Multiple watch rules**: the folder watch takes a list of rules instead of
  one — one folder, action, and preset per rule, each watched on its own.
- **Action chains**: one drop runs several actions in order.
- **Shrink image to a set size**: an image action that fits a picture to a
  size limit the user sets.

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
