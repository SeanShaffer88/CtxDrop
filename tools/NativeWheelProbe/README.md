# Native wheel probe

Original CtxDrop verification code, covered by the repository MIT license. On Windows, run `dotnet run --project tools/NativeWheelProbe -c Release` from a clean probe output directory. The probe creates only an owned hidden drop-target form, sends real `WM_MOUSEWHEEL` messages, verifies persisted logical size and clamped position, and deletes its temporary portable marker/configuration. Existing configuration or marker files cause refusal. It does not construct AppHost, register shortcuts, start watches, change global input settings, or synthesize physical keyboard state.

This verifies the native message contract at the observed DPI. It does not prove physical Ctrl-wheel delivery or inactive-hover routing, other monitor/DPI contexts, visual quality or accessibility.
