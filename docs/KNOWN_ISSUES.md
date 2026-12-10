# Known Issues

| # | Issue | Workaround | Status |
|---|-------|-----------|--------|
| 1 | SmartScreen warning on first run | More info -> Run anyway | Unsigned by design; see Troubleshooting |
| 2 | Dropping onto elevated windows does nothing | Run CtxDrop elevated too, or drop onto a non-elevated window | Windows limitation |
| 3 | LibreOffice conversion of a document open in LibreOffice can fail | CtxDrop uses a throwaway profile, so this is rare; close the document if it happens | Upstream behavior |
| 4 | External packs can only add external-CLI actions | Native handlers cannot come from a pack, by design | See docs/PACKS.md for the contract |
| 5 | `docs/COVERAGE.md` counts are per default config | Custom actions add more | Regenerate with `tools/CoverageGen` |

## Out of scope (deliberately)

- **DRM'd content** - we do not and will not strip or bypass DRM.
- **Live streaming / capture** - CtxDrop is a file transformer, not a recorder.
- **Optical disc ripping** - out of scope; see HandBrake/MakeMKV.
- **Password-protected archives** - not surfaced by default.
- **Codec licensing traps** - where a codec's redistributable license is unclear
  (e.g. H.265 encoding via libx265), we surface the action but ship no codec
  binary; the FFmpeg build the user installs decides. See RUNTIME.md.
- **Cloud APIs** - no upload, transcription or OCR-via-cloud. Any future
  MCP-backed agent actions are opt-in, logged, and off by default.
- **Telemetry** - none.
- **Automatic updates** - none. Settings has a "Check for updates" button that
  asks GitHub once per click and offers the download page; it never runs on its
  own and never downloads or installs anything.
