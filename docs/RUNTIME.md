# Runtime Requirements

| Build | Target | Necessary runtime |
|-------|--------|------------------|
| `CtxDrop.exe` (self-contained, the release download) | net10.0-windows | none |
| Framework-dependent build | net10.0-windows | .NET 10 Desktop Runtime |

CtxDrop uses **.NET 10**. This is a long-term support (LTS) release, with support
until November 2028. A proposal to move to .NET 8 was rejected after review,
because support for .NET 8 stopped in November 2026. With .NET 8, users would have
a runtime without support.

CtxDrop never includes external tools, because of their size and their licenses.
FFmpeg is a one-click download of a known build, with a hash check. CtxDrop finds
LibreOffice and the optional tools on the computer. To see what is installed, run
`CtxDrop.exe deps`.
