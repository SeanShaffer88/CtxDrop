# Writing an external pack

A pack is a .NET assembly that adds actions to CtxDrop. Packs can only add
**external-CLI actions** — declarative rows that run a tool (FFmpeg, or any tool in the
capability registry) through the same job pipeline as the built-in actions. A pack
cannot add native handlers or run code inside CtxDrop, which keeps the trust model
simple: a pack is data about command lines, loaded from a folder you control.

## Quick start

1. Copy `samples/SamplePack` and rename it.
2. Implement `CtxDrop.Core.ICtxDropPack`:
   - `Info` — a `CtxDropPack` with your pack id, a display name, the sections your
     actions belong to, and the tools you need.
   - `Actions` — one `ActionDescriptor` per action, `Kind: ActionKind.ExternalCli`,
     with an argv template (see below).
3. Build in Release.
4. Copy the resulting `.dll` (only that file — do **not** copy `CtxDrop.dll`) into the
   pack folder:
   - default: a `packs` folder beside `config.json` (`%APPDATA%\CtxDrop\packs`), or
   - the folder named by `"pluginDirectory"` in `config.json`. Set it to `""` to
     disable external packs entirely.
5. Restart CtxDrop. Run `CtxDrop.exe deps` to see your pack, its action count, and a
   diagnostic for anything that was rejected.

## The argv template

Each argv element is one process argument — never a shell string, so filenames cannot
inject commands. Placeholders:

| Token | Meaning |
|---|---|
| `{in}` | The input file (exactly one token must contain it) |
| `{out}` | The reserved output file path |
| `{outdir}` | The output file's folder |
| `{outstem}` | The output path without its extension (for tools like Tesseract that append their own) |
| `{basename}` | The input file's name without extension |
| `{ext}` | The input extension without the dot |
| `{opt.key:default}` | A parameter value, from the action's `Params` |

Rules the loader enforces (the same lint the built-in catalog passes):

- Ids match `^[a-z0-9]+\.[a-z0-9._-]+$` and must not collide with a built-in action or
  another pack — a colliding row is rejected, not overwritten.
- An action that declares an output extension needs an `{out}`, `{outdir}` or
  `{outstem}` token.
- Folder-output rows set `OutputIsFolder` and use `{out}` (7-Zip extraction style).
- Rows whose output extension equals the input's (PDF → PDF) set `AllowSameExtension`;
  the pipeline writes `name_converted` so the input is never overwritten.
- Every row's `PackId` is replaced with your pack's id.

## Disabling a pack

Add the pack id to `"disabledPacks"` in `config.json`, like any built-in pack.

## Trust and safety

Only load packs you trust, from a folder only you can write to. A pack's command lines
run with your permissions when you pick its actions — the same trust you give your own
custom actions. CtxDrop never downloads packs, and a pack that fails to load is skipped
with a diagnostic in `CtxDrop.exe deps` and the log; it cannot break the app.
