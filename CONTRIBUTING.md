# Contributing to CtxDrop

Thanks for your interest! This document explains how to get a change merged.

## Quick start

```powershell
git clone https://github.com/SeanShaffer88/CtxDrop.git
cd CtxDrop
dotnet restore CtxDrop.slnx
dotnet build CtxDrop.slnx
dotnet test CtxDrop.slnx
```

Requirements: Windows 10/11 x64 and the .NET SDK from `global.json` (.NET 10).

## Project layout

One executable project; folders, not separate assemblies:

| Path | Purpose |
|------|---------|
| `src/CtxDrop/Core/` | Business logic and the action registry (no UI) |
| `src/CtxDrop/Core/Catalog/` | Pack roster, action descriptors, tool catalog, capability registry |
| `src/CtxDrop/Platform/` | Windows shell/registry integration behind `IPlatformServices` |
| `src/CtxDrop/UI/` | Menu, drop target, settings dialogs |
| `tests/CtxDrop.Tests/` | Unit + integration tests |
| `tools/CoverageGen/` | Regenerates `docs/COVERAGE.md` from the catalog |

## Good first issues

Look for the `good first issue` label. Examples: add a catalog row for a missing
format (see [docs/ADDING-AN-ACTION.md](docs/ADDING-AN-ACTION.md)), write a unit test
for a `PerformanceGuard` edge case, or add a translation for an existing action.

## Pull request checklist

- [ ] `dotnet build CtxDrop.slnx` is clean (no new warnings)
- [ ] `dotnet test CtxDrop.slnx` passes
- [ ] New public types have XML docs and unit tests
- [ ] `CHANGELOG.md` updated under `## [Unreleased]`
- [ ] No new external dependency without an issue + maintainer approval
- [ ] Action ids are unchanged (they are a public contract: pins, saved settings, CLI and MCP use them)

## Code of conduct

Be kind. See [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md).
