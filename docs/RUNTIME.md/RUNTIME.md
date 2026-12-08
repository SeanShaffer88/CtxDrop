# Runtime Requirements

| Build | Target | Runtime required |
|-------|--------|------------------|
| `CtxDrop.exe` (self-contained, the release download) | net10.0-windows | none |
| Framework-dependent build | net10.0-windows | .NET 10 Desktop Runtime |

CtxDrop targets **.NET 10**, which is a long-term support (LTS) release
(supported through November 2028). It previously was suggested to move to
.NET 8; that was rejected on review because .NET 8 left support in
November 2026 - downgrading would have put users on an unsupported runtime.

External tools are never bundled (size and licensing): FFmpeg is a pinned,
hash-verified one-click download; LibreOffice and the optional tools are
located on the machine. See `CtxDrop.exe deps` for what is installed.
