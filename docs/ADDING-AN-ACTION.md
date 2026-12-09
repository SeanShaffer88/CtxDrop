# Adding an action

Most new actions are **data, not code**:

1. Find the pack for your action in `src/CtxDrop/Core/Catalog/` (packs are sections of
   the registry: media, image, docs, text, archives, core).
2. If the action is "run tool X with these arguments", add one `ActionDescriptor` row
   (see `ExternalActions.ExtraRows` for the template) and register it with
   `ExternalActions.Create(descriptor, kind)` in `ActionRegistry.Create`.
   - argv is an **array** with `{in}`, `{out}`, `{outdir}`, `{basename}`, `{ext}` and
     `{opt.key:default}` placeholders - never a shell string.
   - Declare the tool it needs (`Capability.Ffmpeg`, ...). If the tool is new, add one
     record to `ToolCatalog` instead of hard-coding paths.
3. If the action is managed logic, add a handler and a normal registry entry - the
   catalog generates its descriptor automatically.
4. Keep the id stable and dotted (`audio.opus`). Ids are a public contract.
5. Run `dotnet test CtxDrop.slnx` - the catalog lint checks your row (unique id,
   dotted extensions, exactly one `{in}`, an output token when you declare an output).
6. Update `CHANGELOG.md` under `## [Unreleased]`, and regenerate `docs/COVERAGE.md`
   with `tools/CoverageGen` when you add a format.
7. Open the PR.
