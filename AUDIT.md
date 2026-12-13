# Audit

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
