# Development-only portable desktop host

`src/CtxDrop.Desktop` is the Avalonia .NET 10 host for Windows, Linux and macOS. It composes the same action registry and transactional job runner as the portable CLI/MCP host. It is development-only. Released Windows packages use the native WinForms host; no Linux or macOS packages are released.

Appearance defaults to the system light/dark theme and accent at launch. Explicit saved theme or accent overrides take precedence. Window bounds are clamped to available displays and scale. This does not establish qualification across every display/DPI transition.

## Saved runs and cancellation

Before a normal action starts, the host saves its exact accepted file list, original folder origins, parameters and output directory. New files subsequently added to a selected folder do not enter that saved job. Source-changing actions require an explicit review; the reviewed selection and output location are frozen while the dialog is open.

Startup shows saved runs without starting work. Resume skips results recorded complete; uncertain files require a separate explicit choice because a crash can occur between committing output and recording its result. Discard removes only the saved record. It does not delete source or output files. Changed or missing files are classified by the canonical resume planner.

Closing during work requests cancellation and closes after the job's cleanup finishes. Completed per-file results are removed from the pending list; failed, canceled and unselected work remains available for review. Sensitive-input actions are deliberately not queued: start them again and enter the private input for that run. No password or private-file path is saved for replay.

## Platform and verification limits

Release CI targets Windows. Earlier source checkpoints were tested on Ubuntu/macOS, and an owned X11/Xvfb/Openbox Linux action flow was observed. These historical checks do not make Linux/macOS supported releases. A successful publish is not a GUI test.

The host currently exposes action selection, parameters, output selection, execution/cancellation, results, settings and recovery. Advanced Windows management workflows and complete portable UI localization have not all migrated. Image codec/metadata differences and abrupt Unix process-cleanup limits are documented in the [Runtime contract](../src/CtxDrop.Runtime/README.md). These are open parity boundaries rather than claims of complete Windows UI equivalence.

Avalonia's optional build telemetry assets are excluded explicitly. The portable distribution includes the native-library license notices under `Licenses`; optional external engines and models are separately provisioned and are not bundled.
