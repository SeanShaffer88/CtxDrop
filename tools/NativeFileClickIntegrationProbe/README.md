# Live File-Click Integration Probe

Original Windows x64 verification code under the repository MIT license. It consumes an immutable native application snapshot and runs its real `AppHost`, `FileClickHook`, resolver and `MenuForm` on the actual STA message loop. It never calls the hook callback, resolver or `OpenMenu` as a substitute for a gesture.

The probe uses original Win32 `SendInput` because the documented Sky API cannot keep a chord held across a separate click. Its tagged pass-through mouse observer acknowledges only its own injected packets. Actual Shell focus/selection and an actual application menu-show event remain the proof of delivery. Injected input is not physical-hardware or screen-reader certification.

## Approval and Ownership

Build and `--help` are inert. Fixture creation, cleanup selftests, direct Desktop fixtures and live input are separate explicit commands. Obtain independent code review and the controller's approval for the relevant command before execution. Never overlap the probe with Sky, another input tool or user input.

For Explorer, the controller uses fresh Sky observation and activation of the window showing the exact owned fixture folder. For actual Desktop tests, the user manually exposes the Desktop and leaves it foreground; an Explorer window showing the Desktop folder is not a substitute. The probe retains its strict foreground and unoccluded-target guards. It does not open/activate Explorer, minimize windows, change Desktop visibility, move icons or change settings. An unavailable/occluded view fails closed. No Windows-key shortcut is injected.

If Desktop setup starts on a known Shell window in the bound Explorer process, the probe may select/focus one unoccluded icon whose full basename uniquely matches a receipt-listed file. Only `Shell_TrayWnd`, `Shell_SecondaryTrayWnd`, `Progman` and `WorkerW` qualify. It rechecks the captured foreground, view, key state and exact item identity before that single UIA action. The actual Desktop root must then be foreground, with the exact file focused and solely selected; otherwise no input follows. Foreign windows, ordinary Explorer folders, ambiguous names and occluded icons remain blocked. This test-only bootstrap does not change product focus behavior.

The final native-only validator runs in the UIA worker after provider reads and immediately before selection/focus. A bootstrap lifetime is canceled on timeout, cancellation or host exit; the worker checks it before validation, before Select and between Select and SetFocus. A delayed provider cannot newly start those actions after expiration. An already-started cross-process COM action cannot be undone, and the remaining interval between validation and action is not atomic.

`prepare --desktop` creates exactly two GUID-owned direct Desktop files (TXT/PDF with the same stem) and one GUID-owned empty Desktop directory. It never overwrites an entry. The receipt records exact paths, hashes and native file identities. Keep that receipt. Cleanup holds one verified no-reparse DELETE handle through hashing and native disposition; changes, locks, reparse entries and nonempty directories are preserved and reported. There is no path-delete fallback or recursive Desktop deletion. Owned work evidence is retained.

## Build and Runtime Snapshot

Use the verified installed .NET 10 SDK and Windows Desktop runtime. Through the DevTools build runner, execute the equivalent argument arrays below, with NEW private output directories:

```powershell
dotnet publish src/CtxDrop/CtxDrop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=false -p:IncludeNativeLibrariesForSelfExtract=false -p:PublishReadyToRun=false -o <NEW_HOST_DIRECTORY>
dotnet build tools/NativeFileClickIntegrationProbe/NativeFileClickIntegrationProbe.csproj -c Release -p:HostDirectory=<HOST_DIRECTORY> -o <NEW_PROBE_DIRECTORY>
```

The probe references the actual `CtxDrop.dll` and `CtxDrop.Domain.dll`; it does not rebuild or copy their implementation. No friend declaration, product source change or additional runtime dependency is required.

Combine the flat host and probe outputs in another NEW private runtime directory. Duplicate names are accepted only when both bytes/hash agree. Refuse reparse members and any existing portable marker or configuration. Copy the repository license too. Create UTF-8 `runtime-manifest.json` with these case-sensitive fields:

```json
{
  "Schema": "ctxdrop.live-file-click-runtime/1",
  "Revision": "<exact 40-character application source revision>",
  "Files": [
    { "Name": "CtxDrop.dll", "Sha256": "<SHA256>" },
    { "Name": "CtxDrop.Domain.dll", "Sha256": "<SHA256>" }
  ]
}
```

Include every top-level DLL in `Files`, not only those two examples. Record the manifest SHA-256 and the probe EXE/DLL hashes. The application `ProductVersion` revision must match `Revision`. During a live case the manifest is hash-checked, dependencies are held against replacement and only manifest-listed managed assemblies may resolve from that private copy.

## Explicit Modes

```text
NativeFileClickIntegrationProbe.exe --help
NativeFileClickIntegrationProbe.exe cleanup-selftest --parent <TASK_WORK> --allow-owned-work-tests
NativeFileClickIntegrationProbe.exe diagnostics-selftest --parent <TASK_WORK> --allow-owned-work-tests
NativeFileClickIntegrationProbe.exe prepare --parent <TASK_WORK> --desktop --allow-fixtures
NativeFileClickIntegrationProbe.exe inspect --receipt <RECEIPT_JSON> --receipt-sha256 <HASH> --surface Explorer
NativeFileClickIntegrationProbe.exe run --receipt <RECEIPT_JSON> --receipt-sha256 <HASH> --surface Explorer --scenario positive-txt --runtime-sha256 <HASH> --source-revision <REVISION> --allow-live-input
NativeFileClickIntegrationProbe.exe cleanup --receipt <RECEIPT_JSON> --receipt-sha256 <HASH> --allow-cleanup
```

`TASK_WORK` must be the controller-selected existing private work directory. `prepare` returns a NEW `followup-fileclick-<GUID>` directory, exact receipt path and receipt hash. It also creates inert work-folder TXT/PDF, another TXT and one directory. The cleanup selftest always uses work fixtures only, regardless of Desktop options; it checks exact deletion, held-handle rename denial and changed-hash/replaced-ID/hardlink/reparse/busy-writer/nonempty-directory refusal. No UI or input runs in that mode. Opened offline/recall entries are refused before hashing.

The diagnostics selftest performs pure x64 ABI/payload marshal checks and nonzero unique 31-bit tag generation, plus fake-send accounting. It never starts a hook or sends input. The bounded 31-bit tags are a compatibility experiment, not an established fix for the earlier receipt timeout; the observer still requires full pointer-sized exact equality, the expected message and the injected flag. INPUT40, MOUSEINPUT32, MSLLHOOKSTRUCT32 and MSG48 layouts are asserted before live observation. Pure roundtrips do not establish native delivery. Observer callback records and private pump-health messages remain deferred. It verifies that primary and cleanup errors are retained separately, counts/owned-state survive cleanup failure, and a pre-input guard failure causes zero cleanup packets. Actual cases retain before/after-cleanup phases and exact accepted-input counts, including failure paths. An initial `inputInjected=false` field is not evidence of zero injection without those final counters.

For each live case, make a NEW runtime copy under `<fixture-root>/cases/<GUID-only-case-name>`; keep every native-opened path below 260 characters. Copy all reviewed runtime files and `runtime-manifest.json`; do not copy state from another case. Run that copy's executable with the exact pinned receipt/runtime hashes. It creates its own private portable marker/configuration, with watches and the toggle hotkey off. A case with existing marker/configuration is refused.

For Explorer and Desktop separately, run `positive-txt`, `positive-pdf`, `ordinary-click`, `extra-modifier`, `wrong-key`, `blank`, `directory`, `disabled` and `reconfigure`. `default-chord` additionally tests Ctrl+Alt+click with no letter key. `legacy-chord` tests a saved Ctrl+Alt+F setting when the registered-shortcut conflict check permits it. Standard cases use Ctrl+Alt+F24; reconfiguration uses F23. The harness selects/focuses the other same-stem file first and verifies the actual sole selected Shell path before the gesture.

After the actual STA pump starts, the probe atomically publishes `case-ready.json` and emits `CASE_READY <path>`, before any UIA setup or input. Its new-only Local AutoReset event binds the exact case, receipt/runtime/source hashes and process identity. The controller verifies this file once, activates Explorer with Sky or confirms the manually exposed actual Desktop, stops Sky activity and sets that exact event once through trusted CLI. The asynchronous GO wait is bounded to 60 seconds and leaves the STA pumping. Use an outer runner bound of 150 seconds to allow readiness plus the existing case/cleanup budget; input receipt deadlines remain two seconds. Timeout/cancellation unregisters the wait and disposal closes the event. GO is coordination only; all target guards run afterward.

Before each packet, the probe checks the intended foreground/view, current owned item identity and relevant key/button state. It checks the actual cursor again before the button packet. Only successfully injected key-downs are released, once, in `finally`; no user-held key is released. Chord keys remain down across mouse-up until the actual menu-show event or bounded negative observation completes. Every `SendInput` count is checked. No input retry, polling loop, clipboard discovery or keyboard log is used.

Every positive must show exactly one real menu for exactly the expected absolute file path, preserve the captured point, match current DPI/work-area clamping and leave source hashes unchanged. A negative waits a bounded three seconds and rejects a still-pending/timed-out resolver. Closing the real menu exercises normal host exit. The probe checks hook/thread shutdown and retains `case-evidence.json` in that case's private directory. A nonempty private application log requires review and fails the case.

UIA calls use a dedicated MTA worker with one active provider call. A timeout aborts the scenario and prevents another request while that provider remains active; it does not cancel a blocked COM call. The report records that limitation. A naturally pending generation race is not manufactured or claimed; existing cancellation/generation tests remain distinct evidence.

Run all commands through the verified DevTools runner to retain actual child exit codes and logs. Failed scenarios retain evidence for diagnosis and Architect-approved fixes. A compiled tool, a mouse receipt or a point-resolver result alone is not a successful full-gesture test.

## API Sources

- [SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput) and [SetWinEventHook](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwineventhook).
- [UIA threading](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-threading), [SetFocus](https://learn.microsoft.com/en-us/windows/win32/api/uiautomationclient/nf-uiautomationclient-iuiautomationelement-setfocus) and [SelectionItem.Select](https://learn.microsoft.com/en-us/windows/win32/api/uiautomationclient/nf-uiautomationclient-iuiautomationselectionitempattern-select).
- [Windows SDK UIAutomationClient declarations](https://github.com/microsoft/win32metadata/blob/main/generation/WinSDK/RecompiledIdlHeaders/um/UIAutomationClient.h); existing canonical Shell COM bindings use `ShObjIdl_core.idl` order.
- [CreateFileW](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfilew), [GetFileInformationByHandle](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getfileinformationbyhandle), [GetFinalPathNameByHandleW](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getfinalpathnamebyhandlew), [one-byte FILE_DISPOSITION_INFO](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_disposition_info) and [SetFileInformationByHandle](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-setfileinformationbyhandle).
- Owned-work junction refusal fixture: [REPARSE_DATA_BUFFER](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ntifs/ns-ntifs-_reparse_data_buffer) and [FSCTL_SET_REPARSE_POINT](https://learn.microsoft.com/en-us/windows/win32/api/winioctl/ni-winioctl-fsctl_set_reparse_point). Unsupported creation fails the selftest; it never enables a privilege or changes security settings.
- [.NET 10 Application.Run](https://learn.microsoft.com/en-us/dotnet/api/system.windows.forms.application.run?view=windowsdesktop-10.0).
