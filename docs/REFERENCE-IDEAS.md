# Supplied file-operation references

The user supplied [tty-file](https://github.com/piotrmurach/tty-file) and [zap](https://github.com/programmersd21/zap). Their README, license and selected implementation sources were reviewed before choosing integration boundaries.

| Reference | Reviewed revision | Useful patterns | CtxDrop decision |
|---|---|---|---|
| tty-file, Ruby, MIT | `42c3e63f75b6b458c78ccfe0e932121efbfcee76` | Previewing changes, reporting conflicts and unchanged content, explicit operation boundaries | Keep the existing C# output planner, comparison and transaction modules; use explicit review and conflict reporting for file-management operations. |
| zap, Go, MIT | `1ae44e71b6d17afd9a1989ac824d9ceea60f1d30` | Same-file safeguards and measured transfer progress | Validate file identity and destination conflicts. Do not derive transfer speed or ETA from CtxDrop's generic progress percentage. |

No Ruby or Go runtime, executable, or copied implementation from these projects is bundled. This reference review does not claim complete feature parity. A general CLI dry-run command and measured byte-transfer ETA are not committed roadmap requirements for this release.
