# Testing Strategy

CtxDrop has one test project today, split by what a test needs:

| Tier | Where | Scope | Runs in CI |
|------|-------|-------|-----------|
| Unit | `tests/CtxDrop.Tests` | Pure logic: path handling, collision suffixes, argv building, detector, catalog lint, template resolver, performance guard | Yes, every push |
| Integration | `tests/CtxDrop.Tests` | Real filesystem I/O in temp dirs; no external binaries | Yes, every push |
| E2E (opt-in) | `tests/CtxDrop.Tests`, `[Trait("Category","E2E")]` | Requires FFmpeg/LibreOffice installed | No - nightly / manual |

## Running locally

```powershell
dotnet test CtxDrop.slnx                            # unit + integration
dotnet test CtxDrop.slnx --filter Category=E2E     # E2E (needs the tools installed)
```

CI also runs the whole suite on a UTC+9 clock under the de-DE, tr-TR and ar-SA cultures (`world-tests` in
`.github/workflows/tests.yml`). To do the same locally, set the culture before running; the UI language stays
English:

```powershell
$env:CTXDROP_TEST_CULTURE = 'tr-TR'; dotnet test CtxDrop.slnx; Remove-Item Env:CTXDROP_TEST_CULTURE
```

## Testing breadth (the catalog)

There are ~93 actions; they are not E2E-tested one by one. Instead:

1. **Catalog lint** (every push): every descriptor from the live registry has a unique,
   well-formed id; extensions are dotted or `*`; external rows have an argv template with
   exactly one `{in}` and an `{out}`/`{outdir}` when they declare an output; native rows
   name a registered handler; a row that needs no tool is never external.
2. **Template golden tests**: representative descriptors resolve a pathological filename
   (`a b; rm -rf .mp4`) to a single argv element - argv is an array, never a shell string.
3. **Capability smoke tests** (nightly, `Category=E2E`): one representative action per
   external tool, run on a tiny fixture, asserting exit 0 and output header bytes.
4. **Native handlers** are covered by the unit/integration tests for the underlying
   operations (image, text, archive, document logic).

## Coverage policy

- PRs must not drop project coverage by more than 1% (see `codecov.yml`).
- New public types ship with unit tests.
