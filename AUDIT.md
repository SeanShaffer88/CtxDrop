# Audit

## Current evidence index — December 19, 2026

[Version 1.9.0](https://github.com/SeanShaffer88/CtxDrop/releases/tag/v1.9.0) is the current stable Windows 11 x64 release from `7c7c95bef9cede95fceca29f1a689aee86052f96`. Exact-source [CI](https://github.com/SeanShaffer88/CtxDrop/actions/runs/50526172398) and [Tests](https://github.com/SeanShaffer88/CtxDrop/actions/runs/50526172421) passed: 1,841 app tests passed, two opt-in desktop tests skipped, plus 44 domain, 37 background-removal and 24 portable tests. The [promotion run](https://github.com/SeanShaffer88/CtxDrop/actions/runs/50527868253) published the qualified packages.

Exact-package checks covered Windows 11 clean install, upgrade from 1.8.0, Settings removal and retained fixture data; PortableApps update and relocation; standalone CLI; MCP execution; and timestamped frame OCR. These checks do not establish each-action end-to-end coverage. Narrator speech, physical mixed-DPI transitions and physical hold-click gestures remain open. See the [quality checklist](docs/QUALITY-GAP-CHECKLIST.md) and [testing guide](docs/TESTING.md). Codecov upload failed authentication in the otherwise successful CI run; generated local coverage and a successful external upload are separate evidence.

## Historical undo and restore audit — December 13, 2026

Date: December 13, 2026. Scope: the safety of undo and restore, and the release status. This is not a full security review.

## Found and fixed

| Problem | Fix |
|---|---|
| Restore could replace a newer edit of an input | Restore stops, and keeps the newer file and the backup |
| Retention could remove the only copy after a blocked restore | CtxDrop keeps that batch until a restore succeeds |
| Undo could delete an edited output that had the same size and time | Undo compares the content |

## Checks

Automated tests run on Windows in GitHub Actions. The layout proof clicks the real windows.

## Known limits

- A file can change between the last check and the copy.
- Backup batches that were never blocked still expire.
- Batches from earlier versions have no output content to compare. For their outputs, undo compares the size and the time.
- The Avalonia preview cannot delete a backup or save a copy.
- A native speaker did not check the new translations.
- The manual checks in [ROADMAP.md](ROADMAP.md) and the items in [docs/KNOWN_ISSUES.md](docs/KNOWN_ISSUES.md) are open.
