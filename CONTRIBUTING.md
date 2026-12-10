# Contributing to CtxDrop

Thank you for your help. This document tells you how to get a change merged.

## Quick start

```powershell
git clone https://github.com/SeanShaffer88/CtxDrop.git
cd CtxDrop
dotnet restore CtxDrop.slnx
dotnet build CtxDrop.slnx
dotnet test CtxDrop.slnx
```

You need Windows 10/11 x64 and the .NET SDK that `global.json` names (.NET 10).

## Project layout

There is one executable project. It uses folders, not separate assemblies:

| Path | Purpose |
|------|---------|
| `src/CtxDrop/Core/` | Business logic and the action registry (no UI) |
| `src/CtxDrop/Core/Catalog/` | Pack roster, action descriptors, tool catalog, capability registry |
| `src/CtxDrop/Platform/` | Windows shell and registry integration behind `IPlatformServices` |
| `src/CtxDrop/UI/` | Menu, drop target, settings dialogs |
| `tests/CtxDrop.Tests/` | Unit and integration tests |
| `tools/CoverageGen/` | Makes `docs/COVERAGE.md` again from the catalog |

## Good first issues

Look for the `good first issue` label. Examples:

- Add a catalog row for a format that is not there. Refer to [docs/ADDING-AN-ACTION.md](docs/ADDING-AN-ACTION.md).
- Write a unit test for an edge case of `PerformanceGuard`.
- Add a translation for an action.

## Pull request checklist

- [ ] `dotnet build CtxDrop.slnx` gives no new warnings
- [ ] `dotnet test CtxDrop.slnx` passes
- [ ] New public types have XML docs and unit tests
- [ ] `CHANGELOG.md` has an entry under `## [Unreleased]`
- [ ] No new external dependency without an issue and approval from the maintainer
- [ ] Action ids do not change (they are a public contract: pins, saved settings, the CLI and MCP use them)
- [ ] Text that people see uses Simplified Technical English (ASD-STE100): short sentences, active voice, no contractions

## Code of conduct

Be kind. Refer to [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).
