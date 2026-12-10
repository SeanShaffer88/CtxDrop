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
