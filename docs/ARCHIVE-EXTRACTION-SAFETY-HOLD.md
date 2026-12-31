# External archive extraction safety hold

The existing archive.extract7z ID remains registered. It is **not** enabled
in the candidate. Its generic external tool implementation previously
accepted a nonzero process exit if a temporary output folder contained any
entry. A warning, failed CRC, damaged archive or interrupted extraction
can produce such a partial folder. Its broad advertised formats also lack
an independently qualified archive-member and output-manifest contract.

The candidate refuses before tool resolution, output reservation, job journal
or background execution. Menu shows the safety reason even when 7-Zip is
installed; discovery, CLI, MCP, watch, saved chains and resume cannot run the
blocked route. Existing ZIP and TAR implementations and 7Z compression are
unchanged. A blocked past chain definition remains saved; it cannot run a
shortened set of steps. The stable ID remains in the unfiltered catalog with
available=false and its explicit reason.

The separately retained extraction receipt check rejects any nonzero exit,
stall or cancelled token regardless of partial output. A zero exit only
passes that one check; it cannot establish member, content or output safety.
The synthetic tests cover preflight/direct/job/chain refusal, malformed
inputs, warning/CRC/error/partial staging, canceled and stalled receipts,
and preservation of existing route identities. All 13 focused extraction-gate
cases passed at preceding source checkpoint f1e1a13. No 7-Zip child process
or actual archive CRC verification occurred. Final versioned source and native
package qualification are still pending.

## Reopening conditions

Do not re-enable until all of the following are independently qualified:

- Pin the supported maintained local executable identity, version, license and
  exact bytes. Do not silently resolve an arbitrary PATH executable or
  download an engine. Review only the requested narrow input formats.
- Capture a source identity/content snapshot with a held ordinary local
  NTFS handle. Bound packed size, member count, path length/depth, expanded
  total and individual bytes, time, memory, process output, and free space.
  Reject unknown encrypted/password-handshake, malformed, multivolume,
  nested or unsupported cases until separately qualified. No password
  guesses, logs, argument exposure, or interactive tool prompts.
- Parse a deterministic complete member manifest without trusting
  delimiter-ambiguous tool text. Validate portable names and Windows
  collisions (case, normalization, reserved device paths, ADS, traversal,
  absolute/UNC/device paths, links, reparse points, sparse/special entries,
  duplicate paths, parent-file conflicts). Never treat text as a shell path.
- Use independently enforced output containment (not just a CLI output-folder
  argument). The tool must not write outside a new owned staging directory
  even for malicious archive metadata. If a direct process cannot meet the
  requirement, use a reviewed streaming API that exposes validated regular
  member data, bounded writes and held destination identity without trusting
  engine-chosen paths. No overwrite or implicit system-shell replacement.
- Check each output against the exact approved manifest: all and only expected
  regular entries, exact lengths, available content integrity evidence,
  no changed source or destination, no links, no duplicate/case collisions.
  Require complete process success and cancellation check. Only then publish
  via the existing transactional folder commit and recovery journal. Treat
  partial, nonzero, interrupted, unsupported or unverifiable output as
  failure, never as a successful warning result.
- Independently test malformed headers, corrupted payload/CRC, unsafe paths,
  blocked links, resource overrun, interrupted/mutated inputs, conflicting
  destination, and actual tool identity. Verify nothing escaped staging,
  originals and existing outputs unchanged, and exact success/failure/undo
  receipts. Compile and run source tests, then native menu and exact package
  qualification in a disposable offline Windows 11 guest.

This hold does not claim that any other archive format or engine has gained
support. Broad read-only archive context extraction, selective TAR extraction,
parallel ZIP acceleration and archive repair remain separate roadmap items.

A source-only follow-up documents the exact official 26.06 lossy listing finding and SDK raw-property/callback candidate, and adds only an unconnected synthetic contract: [7z raw metadata pilot](7Z-RAW-METADATA-PILOT.md). It does not reopen extraction. The serial compression comparison is separately scoped in [parallel ZIP qualification plan](PARALLEL-ZIP-QUALIFICATION-PLAN.md).
