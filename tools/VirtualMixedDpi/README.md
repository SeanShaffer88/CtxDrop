# Virtual mixed-DPI qualification helper

Plan/Inspect reads explicit VM configuration without changing it. Both return exit 3 (Blocked) because configuration alone cannot prove guest DPI. Errors throw and return a nonzero PowerShell error exit. Capture/Evaluate are implemented; actual guest-native and mixed-DPI qualification remain separate verification gates.

```powershell
pwsh -File tools/Test-VirtualMixedDpi.ps1 -Mode Inspect -VmId 998a3675-be5a-41cc-ab1b-d13e2dfde243
```

The standalone .NET 10 WinForms project requires Windows 11 x64 VirtualBox for Capture/GUI. It sets and checks PerMonitorV2 awareness before windows. Root controls ordinary guest UI. No driver installation or display-setting changes occur.

Capture checks active topology, pinned owned target process/windows and geometry bookends. Full qualification requires real guest execution and root visual checkpoints. Virtual evidence is additive; physical mixed-DPI remains unqualified. Declared synthetic receipts are rejected for runtime qualification. Deliberate JSON forgery cannot be cryptographically detected; runtime receipts require pinned execution evidence and root visual observation.

Code is original project work under the repository MIT license. No third-party packages are added.

## Capture and Evaluate

Build standalone: `dotnet publish tools/VirtualMixedDpi/VirtualMixedDpi.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o <new-stage>`. Freeze source and hash the EXE before transport. Successful compilation is not guest qualification.

`VirtualMixedDpi.exe --capture request.json <source-sha256>` performs one guest-only capture. Request fields are RunId, Checkpoint, Pid, StartUtc (UTC round-trip string), Image (exact canonical path), ImageSha256 (lowercase), Output (new JSON), DelayMs (0..30000). Output must directly occupy LOCALAPPDATA/CtxDrop-qualify-RunId. Existing outputs/reparse ancestors are rejected. Capture waits once, then has a five-second budget. Tiny16x16 nonactivating PMv2 helper windows measure each monitor and are destroyed before target geometry. No titles/control text/input contents, target messages, injection, hooks, timers, polling, settings changes, target closure or downloads occur. Visible owned top-level/popups/children are read; PID/start/path/hash/geometry/DPI/topology bookends detect instability.

No arguments opens an Arm Capture GUI. Wireframe:

```text
Run ID                 [run1                       ]
Checkpoint             [settings-a                 ]
Exact image path       [C:\owned\CtxDrop.exe       ]
Image SHA256           [pinned target hash         ]
Source SHA256          [pinned source freeze hash  ]
PID (0 = unique path)  [0                          ]
Delay milliseconds     [10000                      ]
[Arm capture]          Ownership/output explanation
```

Unique-path discovery selects the exact image basename, reads matching process paths only, disposes each Process and refuses ambiguity or inaccessible candidates. It never reads unrelated window titles. The GUI hides before the single delay so root can open a real cascade; it exits without a completion dialog/focus request. Failure receipts contain exception type only, no raw path dumps. `--calibrate` retains the feasibility-only screen readout. No shares are created. JSON/image paths require local drive paths and reject UNC, device paths, alternate streams and reparse ancestors.

`VirtualMixedDpi.exe --evaluate evaluation.json` expects Receipts (3..64 ordered file paths), VisualCheckpoints (separate checkpoint IDs), Output (new verdict file). Evaluate requires matching run/source/tool/target/PID-start identities, timestamps, two distinct extended monitors with unequal measured DPI, PM-aware matching target DPI, valid/reachable top-level bounds and a persistent HWND A-to-B-to-A transition. Popup recreation is not inferred. Child bounds cannot certify ToolStrip text or critical action readability: root's visual checkpoint is mandatory. A Pass covers the supplied transition, not the whole tile/menu/cascade/Settings matrix or monitor-removal cases.

SourceSha256 is an explicit operator source-freeze assertion, not authenticated by the helper. Pin execution and transport evidence to it. Declared Synthetic/unknown receipt origins cannot pass; JSON parsing cannot detect deliberate forgery. Native failures/unstable bookends never produce Pass.

Limits:32monitors,512owned visible HWNDs,4MiBJSON,64evaluation checkpoints. Verdict states Pass/Fail/Unsupported/Blocked/Incomplete; exit0successful capture or evaluator Pass,2evaluator Fail,3other incomplete/unsupported states. Capture success is not qualification Pass. Wrapper Capture/Evaluate dispatch also requires Helper, HelperSha256, InputFile; Capture additionally SourceSha256. Owned helper execution is capped at50seconds.

`VirtualMixedDpi.exe --selftest` runs37policy/parser/containment fixtures;0only if all pass,2otherwise. Cases cover equal/clone/one-display, same-DPI transitions with an unused unequal-DPI third display, wrong run/PID/start/image/source/tool, declared synthetic, mismatching DPI, unstable bookends, overflow/invalid bounds, missing windows/visual review, unsafe paths, malformed/oversized JSON and overwrite refusal. Internal positive fixture simulates RuntimeVirtualBox fields to exercise that policy branch; all fixture data is synthetic and never runtime proof. Tests create/remove only a unique temporary owned directory/file. Exception assertions cannot catch their own assertion failures.

Native references: [DISPLAYCONFIG_PATH_INFO](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/ns-wingdi-displayconfig_path_info), [DISPLAYCONFIG_MODE_INFO](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/ns-wingdi-displayconfig_mode_info), [EnumChildWindows unused return value](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-enumchildwindows).
