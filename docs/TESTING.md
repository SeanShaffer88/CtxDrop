# Testing Strategy

The solution contains app, domain, background-removal, and portable test projects. The app tests have three tiers, by what each test needs:

| Tier | Where | Scope | Runs in CI |
|------|-------|-------|-----------|
| Unit | `tests/CtxDrop.Tests` | Logic only: path handling, collision suffixes, argv building, detector, catalog lint, template resolver, performance guard | Yes, on each push |
| Integration | `tests/CtxDrop.Tests` | Real file system I/O in temporary folders; no external binaries | Yes, on each push |
| E2E (opt-in) | `tests/CtxDrop.Tests`, `[Trait("Category","E2E")]` | FFmpeg/LibreOffice must be installed | No - nightly or manual |

## Run the tests on your computer

```powershell
dotnet test CtxDrop.slnx                            # unit + integration
dotnet test CtxDrop.slnx --filter Category=E2E     # E2E (the tools must be installed)
```

CI also runs all tests on a UTC+9 clock with the de-DE, tr-TR and ar-SA cultures (`world-tests` in
`.github/workflows/tests.yml`). To do the same on your computer, set the culture before you run the tests.
The UI language stays English:

```powershell
$env:CTXDROP_TEST_CULTURE = 'tr-TR'; dotnet test CtxDrop.slnx; Remove-Item Env:CTXDROP_TEST_CULTURE
```

## Test all actions (the catalog)

The [generated coverage list](COVERAGE.md) has the registered action count for default settings. The menu only shows actions that fit the input, and compatibility aliases may share one menu entry. There is no E2E test for each action. These tests
cover them:

1. **Catalog lint** (on each push): each descriptor from the live registry has a unique id
   with the correct form. Extensions start with a dot or are `*`. External rows have an
   argv template with exactly one `{in}`, and with an `{out}`/`{outdir}` when they declare
   an output. Native rows name a registered handler. A row that needs no tool is never
   external.
2. **Template golden tests**: for some typical descriptors, a dangerous file name
   (`a b; rm -rf .mp4`) becomes one argv element. argv is an array, never a shell string.
3. **Capability smoke tests** (nightly, `Category=E2E`): for each external tool, one typical
   action runs on a very small fixture. The test makes sure that the exit code is 0 and
   checks the header bytes of the output.
4. **Native handlers**: the unit and integration tests for the operations below them
   (image, text, archive, document logic) cover these handlers.

## The agent contract

`AgentContractTests` compares the names that AI agents and scripts use with a saved copy,
`tests/CtxDrop.Tests/Contract/agent-contract.json`. The names are: the action ids with their parameter
names, types, defaults and choices; the MCP tools with their inputs and read-only/destructive hints; the CLI
commands and flags; the exit codes; the error codes; and the settings keys. The test does not include display
text (titles, descriptions). If a name changes or is removed, the test fails. When you make such a change
intentionally, make the copy again, review its diff, and add a changelog line:

```powershell
$env:CTXDROP_UPDATE_CONTRACT = '1'; dotnet test tests/CtxDrop.Tests --filter AgentContract; Remove-Item Env:CTXDROP_UPDATE_CONTRACT
```

## Plain English

`PlainEnglishTests` reads the English UI text and the error messages. The test fails if it finds a
contraction ("can't", "isn't", "it's"). All text that people see follows Simplified Technical English
(ASD-STE100).

## The coverage doc

`tools/CoverageGen` makes `docs/COVERAGE.md` from the action catalog. `CoverageDocTests` compares the
committed file with the output of the generator, and fails if they are different. To correct the file, run
`dotnet run --project tools/CoverageGen`.

## Coverage policy

- A PR must not decrease project line coverage by more than one percentage point from its exact base. At least 60% of the changed executable lines must be covered.
- New public types must have unit tests.

## Appearance themes

The Drop-Box and its Settings preview share `TileFace.Paint`. Put new surface effects in `SurfacePainter`, not in the window's sizing or drag handlers. The popup action selection uses the same effects. Keep the old saved theme IDs as aliases; the picker shows their closest design without rewriting the user's colors. Windows theme following is separate from the six designs.

Use `dotnet test CtxDrop.slnx -c Release` for the palette and compatibility tests. They render six distinct surfaces with identical colors at 100%, 150%, and 200% scale, and check the stated label contrast. The hosted Layout proof checks accessible theme names and small-window controls in English and German. It does not test physical monitor changes or run Narrator.

## Restricted MCP qualification

`McpRestrictedTests` covers deny-all startup, misplaced CLI flags, immutable root inputs, bounded canonical text snapshots, existing bundle search/projection, rejected auxiliary options and formats, path traversal and sibling-prefix refusals, hardlinks and linked ancestors, size limits, cancellation and disposal. Protocol tests exercise legacy and modern discovery and denial. The official SDK client exercises allowed reads and denied actions under both protocol families. Wire cancellation uses an owned 4 MiB text fixture and checks that cancellation suppresses its response while ping still succeeds.

These are owned local Windows NTFS fixtures. Actual cloud placeholders, non-NTFS filesystems, hostile concurrent rename and physical-device behavior require separate qualification. No external parser, process, pack or custom action is qualified for restricted mode; dispatch refuses those routes. Run the focused checks with `dotnet test tests/CtxDrop.Tests/CtxDrop.Tests.csproj -c Release --filter "FullyQualifiedName~McpRestrictedTests|FullyQualifiedName~Official_client_uses_restricted|FullyQualifiedName~McpModernTests"`.

## Native qualification evidence

Standard app tests skip opt-in desktop tests. The private desktop harness must run those checks separately; a green standard suite does not replace them. Hosted batch-review and Layout proof runs establish only their tested revision and injected UI behavior. Release 1.9.0 retained separate native folder and batch-review evidence at its implementation checkpoint. No exact release-head batch/Layout dispatch is asserted. Narrator speech, physical hold-click gestures, and physical mixed-DPI transitions require separate observed native checks.

The fixed-drive inspector includes unshown STA tests for blank selection, result clearing and close/cancel lifetime, and two opt-in synthetic desktop tests for Cancel-button and Escape-handler behavior, late-result suppression, busy controls, and restored focus. The hosted native batch review workflow runs these two cases separately with the pinned off-screen desktop helper:

```powershell
python scripts/verify_batch_review_ci.py --harness _proof-tools/harnesses/windows --test-dir tests/CtxDrop.Tests/bin/Release/net10.0-windows --drive-inspection
```

This does not read an actual drive, exercise tray activation, measure DPI/layout, or establish physical keyboard or Narrator behavior. Those checks remain native Windows 11 qualification.

A separate opt-in hosted check reads only the disposable runner's literal `SystemDrive` through the production Windows metadata reader and presentation helper, with no Form or settings access. It compares the drive, file system, capacity and free/available space against the standard .NET `DriveInfo` API (free values can move within the before/after sampling envelope plus 32 MiB). The workflow requires one exact passed test and zero skips. This establishes the real metadata path on that hosted Windows runner, not a user's drive, packaged tray activation, or Windows 11 installer lifecycle.

## Watch diagnostic privacy

The real watch worker test runs four synthetic files through skip, inspection failure, action failure and successful dispatch. It checks fixed event codes and exception classes in a separate log while ensuring no selected filename, directory or exception text appears. Watch job history and the queue remain local and intentionally retain exact paths. Other diagnostics and old log files can still contain private data.

## CI coverage delivery

CI retains raw XPlat Cobertura reports for the tested checkout and its exact base in `cobertura-coverage` and `cobertura-coverage-baseline`. The base is the pull request target commit, the previous main commit on push, or the first parent on manual dispatch. CI reruns the base tests in a separate checkout on the same runner and fails if either suite, report gate, or comparison fails. Both coverage builds override `DebugType=portable`. `scripts/Prepare-WindowsCoverage.ps1` copies four .NET 10 Windows Desktop runtime assemblies into the Windows test output so Coverlet can resolve WinForms enum metadata; the PAF proof rebuilds in a separate intermediate directory with the normal release settings. The gate refuses reports that omit the Windows entry point. The bounded Windows report guard rejects missing or oversized evidence, links and XML DTDs; it requires five distinct validated reports on each side: the four ordinary suites plus actual off-screen WinForms coverage. Historical bases require the original four native cases; the recovery candidate and subsequent versions require all seven. No native report is retained unless every expected case passed.

`scripts/coverage-gate.py` maps reports onto versioned production C# files under `src/`. It unions hits by source file and line rather than averaging reports. Patch coverage counts executable head lines in zero-context Git addition ranges; removed lines and files without changed executable lines are not counted, and renamed production files count as additions. A changed source that is entirely missing from instrumentation fails closed, as does a still-versioned source that was reported only in the baseline. No patch percentage is claimed when no applicable lines were changed. The gate runs without a Codecov account or upload. It preserves the previous numeric thresholds; repository source mapping and coverage denominators may differ from Codecov's reporting. It does not measure branch coverage or physical UI behavior; it measures actual WinForms code exercised by the scoped off-screen desktop tests. Run `python scripts/test-coverage-gate.py` for synthetic regressions.

## Recovery queue interruption checks

RunHistoryTests and DesktopRecoveryTests hold missing or damaged evidence for explicit retry. The three opt-in native Win32 recovery dialog cases exercise the actual saved-run menu on an off-screen desktop: Later preserves the pending entry, Retry runs the explicitly selected file, and a locked queue refuses to start and preserves the existing queue bytes. The locked case then tests a writable queue with a locked history file, checking no handler ran, all pending inputs remain, the journal bytes match and no obsolete stage remains. A syntactically malformed journal is also preserved and refuses restart rather than replacing unknown prior records; repair of corrupt history is not claimed. These checks do not simulate power loss or establish identity of previously committed outputs.

## Media verification limits

The configured FFmpeg inspection and decode checks refuse a broken tool, excessive output or an expired deadline before publishing the output. Metadata probes use a 30-second wall deadline, 2,097,152 combined decoded characters, and 65,536 characters per line. The 256 MiB full-decode size cap is unchanged; larger files still receive only a stream inspection. These are tool-process budgets, not a sandbox or a full container-format proof. The native synthetic executable in MediaVerificationTests checks the output transaction failure path; real FFmpeg fixture runs are separate.

### Committed output recovery

The result journal reuses regular-file NTFS identity, size, write and change-time metadata from the commit's existing undo receipt. Resume opens only local ordinary files without sharing writes or deletes, rejects aliases, and never rehashes contents on the UI thread. At most 32 outputs per recorded job and 512 probes per resume are checked; legacy, folder, unavailable and over-budget output evidence stays uncertain. This is not a full-content rehash, a folder-manifest comparison, or a guarantee against later concurrent changes. The real job tests verify unchanged, edited, deleted, replaced, legacy, locked, mismatched, incomplete, duplicate, remote and folder evidence, changed inputs, bounded probe counts, and an actual second-output collision after first-output publication. The existing opt-in native Retry case then changes the committed output and exercises Later on the next recovery prompt, verifying unchanged journal, queue, original and edited output. An incomplete publication is not a known clean failure; the user sees a warning. No power-loss claim.
