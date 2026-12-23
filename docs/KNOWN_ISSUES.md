# Known Issues

| # | Issue | Workaround | Status |
|---|-------|-----------|--------|
| 1 | SmartScreen shows a warning the first time that you run CtxDrop | Verify source and SHA-256; stop if unverified | [Troubleshooting](TROUBLESHOOTING.md#windows-protected-your-pc-smartscreen) |
| 2 | A drop on an elevated window does nothing | Run CtxDrop elevated too, or drop on a window that is not elevated | Windows limit |
| 3 | A LibreOffice conversion of a document that is open in LibreOffice can fail | CtxDrop uses a temporary profile, so this does not occur frequently. If it occurs, close the document | Behavior of LibreOffice |
| 4 | External packs can add only external-CLI actions | A pack cannot add native handlers. This is intentional | Refer to docs/PACKS.md for the contract |
| 5 | The counts in `docs/COVERAGE.md` are for the default settings | Custom actions add more | Make the file again with `tools/CoverageGen` |

## Action menu after a change to 175% scale

In 0.23.0-beta.3, the menu title and preview can overlap after you change Windows display scale to 175% without signing out. The 1.0 source includes a fix. A Windows 11 VM test kept the menu readable from 100% to 175% and back to 100%. That test did not use two physical displays.

## Not in scope (intentional)

- **Content with DRM**: CtxDrop does not remove or go around DRM, and it never will.
- **Live streams and screen capture**: CtxDrop changes files. It does not record.
- **Optical disc ripping**: not in scope. Use HandBrake or MakeMKV.
- **Archives with a password**: not shown by default.
- **Codec license problems**: when the license of a codec is not clear (for
  example H.265 encoding through libx265), CtxDrop shows the action but does not
  include a codec binary. The FFmpeg build that the user installs decides. Refer
  to RUNTIME.md.
- **Cloud APIs**: no upload, cloud transcription or cloud OCR. If agent actions
  that use MCP come in the future, they will be off by default, the user must
  turn them on, and CtxDrop will log them.
- **Telemetry**: CtxDrop sends no application telemetry. Optional engines are independent local programs; the adapters apply documented update/telemetry opt-outs, and the separate ONNX process sets its lifetime opt-out before initialization. This is not a network-capture certification of arbitrary third-party tools or models.
- **Automatic updates**: none. Settings has a "Check for updates" button. Each click
  asks GitHub one time and shows the download page. The check never starts
  automatically, and it never downloads or installs anything.
