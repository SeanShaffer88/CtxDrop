# Adding an action

For most new actions, you add **data, not code**:

1. Find the pack for your action in `src/CtxDrop/Core/Catalog/`. The packs are
   sections of the registry: media, image, docs, text, archives, core.
2. If the action runs tool X with some arguments, add one `ActionDescriptor` row.
   Use `ExternalActions.ExtraRows` as the template. Register the row with
   `ExternalActions.Create(descriptor, kind)` in `ActionRegistry.Create`.
   - argv is an **array** with `{in}`, `{out}`, `{outdir}`, `{basename}`, `{ext}` and
     `{opt.key:default}` placeholders. It is never a shell string.
   - Declare the tool that the action needs (`Capability.Ffmpeg`, ...). If the tool
     is new, add one record to `ToolCatalog`. Do not write paths in the code.
3. If the action is managed logic, add a handler and a usual registry entry. The
   catalog makes its descriptor automatically.
4. Use a stable id with dots (`audio.opus`). Ids are a public contract.
5. Run `dotnet test CtxDrop.slnx`. The catalog lint checks your row: a unique id,
   extensions with dots, exactly one `{in}`, and an output token when you declare
   an output.
6. Add an entry to `CHANGELOG.md` under `## [Unreleased]`. Then run
   `dotnet run --project tools/CoverageGen` to make `docs/COVERAGE.md` again.
   `CoverageDocTests` fails if the file does not agree with the catalog.
7. Open the PR.
