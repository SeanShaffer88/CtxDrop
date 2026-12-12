# Owned Pipe Deadline Fixture

Original CtxDrop test-only code, covered by the repository's MIT license. Built
with the existing .NET 10 SDK; no packages or application dependencies. The Windows
test project builds and copies it into its own `DeadlineFixture` output directory.
It is not included in application publish/release graphs.

The test supplies two unique, owned local event names and a private PID-record
path. Parent mode starts child mode with inherited stdout/stderr writers, waits
for child readiness, then exits. Child mode emits its PID on both streams and
holds those writers until the test signals release, with a ten-second fallback.
The atomic private record contains only its PID and creation time for exact
cleanup. It never reads CtxDrop settings, writes a host registry key, starts
background work on import or contacts a service.

`ProcessLimitsTests` records per-call monotonic process phases and verifies that
the parent exited while the owned child still held both writers. Tests retain the
300 ms deadline and a two-second cleanup bound after arming. Startup and parent
readiness are observed separately; no timing result implies a sandbox or a bound
on synchronous OS process creation.
