# Test state boundary

The Windows and portable application test projects copy the shared `Fixtures/CtxDrop.portable` marker to their output directories on every build. This selects the documented portable application state boundary beside the test assembly. Settings, action history, queues, logs and application temporary files created by execution tests must remain within that generated test output, rather than the developer's ordinary CtxDrop profile. Pure Domain tests do not initialize application state.

Before manually running an execution test from a copied or custom output directory, verify that its marker is present. A `--no-build` run does not recreate missing build outputs. Build the test project first if its output marker is missing. Tests must use temporary fixture folders for input/output and preserve source files. A marker in test output does not authorize installation, Send To registration or other system integration.

Earlier unmarked test runs could use ordinary CtxDrop settings/history paths. The marker prevents subsequent runs from doing so; it does not establish what earlier tests changed or restore user state. Do not automatically delete or replace a user's configuration or history to compensate for a test failure.
