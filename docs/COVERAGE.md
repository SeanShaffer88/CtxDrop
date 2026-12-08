# Format & Action Coverage

_This file is generated from the action catalog - regenerate it on Windows with
`dotnet run --project tools/CoverageGen -p:EnableWindowsTargeting=true > docs/COVERAGE.md`.
Tiers describe what a user needs installed, not what ships in the box: **every pack ships
in the one executable and is enabled by default**._

| Tier | Requirement | What it unlocks |
|------|-------------|-----------------|
| **0 - Native** | Nothing beyond CtxDrop | Any-file ops, ZIP/TAR, hashing, text/data transforms, PNG/JPEG/BMP/GIF/TIFF image ops, images to PDF |
| **1 - FFmpeg** | One-click install (~114 MB, pinned and hash-verified) | Video and audio conversion, WebP/HEIC/AVIF stills, extract frames/audio, compress/trim/resize/normalize |
| **2 - LibreOffice** | Install LibreOffice (~350 MB; CtxDrop never downloads it) | Word/Excel/PowerPoint/OpenDocument/RTF conversions and document compare |
| **3 - Optional tools** | Per-tool, located when present | ImageMagick, 7-Zip, Pandoc, Tesseract, ExifTool, Poppler, Calibre, Ghostscript - one or more actions each, in the Optional tools pack |

## Packs (121 actions with a default config)

| Pack | Actions | Needs |
|------|---------|-------|
| Media (video & audio) | 35 | FFmpeg |
| Image | 24 | FFmpeg for WebP/HEIC/AVIF only |
| Documents | 16 | LibreOffice |
| Text & data | 15 | - |
| Archives | 4 | - |
| Core (any file) | 14 | - |
| Optional tools | 13 | per tool |

External packs loaded from the pack folder add their own rows on top of these counts.

Counts come from the registry itself (`ActionCatalog.BuildAll`), the same source the
menu, CLI and MCP list from. Run `CtxDrop.exe deps` to see packs and tool status on
your machine, and `CtxDrop.exe actions` for the full action list.
