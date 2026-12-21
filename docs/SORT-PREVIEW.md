# Sort preview (Windows)

```powershell
CtxDrop.exe sort-preview --json -- "E:\Inbox\purchase.txt" "E:\Inbox\session.log"
```

Choose up to 64 explicit files on fixed local NTFS drives. This command does not walk directories, move or rename files, load settings, or call a service. It reports a possible category and the rule that fired; category labels are not paths or instructions to move. No Apply mode is available.

| Suggested category | Evidence |
| --- | --- |
| Receipts | A receipt or invoice heading and a labeled currency total in a UTF-8 sample |
| Logs | At least two timestamped lines with a standard severity label |
| Screenshots | A PNG or JPEG signature and a screenshot-like filename, not image recognition |
| Images | A PNG or JPEG signature |
| Documents | A PDF signature only, not document classification or validation |

The command reads at most the first 16 KiB of each file and does not print the sampled content or full path. Basenames can still contain private information. Missing, locked, linked, offline, remote and unsupported inputs may be skipped or left unclassified: a successful command does not mean every file was classified. Check each item's `status` and `evidence`. Ambiguous or insufficient evidence intentionally yields no suggestion. This is a deterministic first pass, not OCR, a semantic model, or complete coverage of file formats.
