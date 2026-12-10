# Writing an external pack

A pack is a .NET assembly that adds actions to CtxDrop. A pack can add only
**external-CLI actions**. These are declarative rows that run a tool (FFmpeg, or a tool
in the capability registry) through the same job pipeline as the built-in actions. A
pack cannot add native handlers or run code in CtxDrop. Thus the trust model stays
simple: a pack is data about command lines, from a folder that you control.

## Quick start

1. Copy `samples/SamplePack` and give it a new name.
2. Implement `CtxDrop.Core.ICtxDropPack`:
   - `Info`: a `CtxDropPack` with your pack id, a display name, the sections of your
     actions, and the tools that you need.
   - `Actions`: one `ActionDescriptor` for each action, `Kind: ActionKind.ExternalCli`,
     with an argv template (refer to the next section).
3. Build in Release.
4. Copy the `.dll` that the build makes into the pack folder. Copy only that file. Do
   **not** copy `CtxDrop.dll`. The pack folder is:
   - By default, a `packs` folder next to `config.json` (`%APPDATA%\CtxDrop\packs`).
   - Or the folder that `"pluginDirectory"` in `config.json` names. To turn off all
     external packs, set it to `""`.
5. Start CtxDrop again. Run `CtxDrop.exe deps`. It shows your pack, the number of its
   actions, and a diagnostic for each row that CtxDrop rejected.

## The argv template

Each argv element is one process argument. It is never a shell string, so file names
cannot add commands. Placeholders:

| Token | Meaning |
|---|---|
| `{in}` | The input file (exactly one token must contain it) |
| `{out}` | The path of the reserved output file |
| `{outdir}` | The folder of the output file |
| `{outstem}` | The output path without its extension (for tools such as Tesseract that add their own extension) |
| `{basename}` | The name of the input file without the extension |
| `{ext}` | The input extension without the dot |
| `{opt.key:default}` | A parameter value, from the `Params` of the action |

The loader applies these rules. The built-in catalog passes the same lint.

- Ids must match `^[a-z0-9]+\.[a-z0-9._-]+$`. An id must not be the same as the id of
  a built-in action or of an action in a different pack. The loader rejects a row with
  such an id. It does not write over the other action.
- An action that declares an output extension needs an `{out}`, `{outdir}` or
  `{outstem}` token.
- A row with a folder as output sets `OutputIsFolder` and uses `{out}` (as 7-Zip
  extraction does).
- A row with an output extension that is the same as the input extension (PDF → PDF)
  sets `AllowSameExtension`. The pipeline then writes `name_converted`, so that it
  never writes over the input.
- The loader replaces the `PackId` of each row with the id of your pack.

## Disabling a pack

Add the pack id to `"disabledPacks"` in `config.json`, as for a built-in pack.

## Trust and safety

Load only packs that you trust, from a folder that only you can write to. When you
choose an action of a pack, its command lines run with your permissions. This is the
same trust that you give to your own custom actions. CtxDrop never downloads packs.
If a pack does not load, CtxDrop skips it and writes a diagnostic in
`CtxDrop.exe deps` and in the log. A pack cannot stop the app.
