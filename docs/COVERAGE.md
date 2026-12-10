# Format & Action Coverage

_The action catalog is the source of this file. To make it again on Windows, run
`dotnet run --project tools/CoverageGen -p:EnableWindowsTargeting=true > docs/COVERAGE.md`.
The tiers tell what a user must install. They do not tell what is in the download:
**all packs are in the one executable, and all packs are on by default**._

| Tier | Requirement | What it gives |
|------|-------------|-----------------|
| **0 - Native** | Only CtxDrop | Operations on any file, ZIP/TAR, hashes, text/data changes, PNG/JPEG/BMP/GIF/TIFF image operations, images to PDF |
| **1 - FFmpeg** | One-click install (~114 MB, a known build with a hash check) | Video and audio conversion, WebP/HEIC/AVIF stills, extract frames/audio, compress/trim/resize/normalize |
| **2 - LibreOffice** | Install LibreOffice (~350 MB; CtxDrop never downloads it) | Word/Excel/PowerPoint/OpenDocument/RTF conversions and document compare |
| **3 - Optional tools** | Each tool separately; CtxDrop finds the tools that are installed | ImageMagick, 7-Zip, Pandoc, Tesseract, ExifTool, Poppler, Calibre, Ghostscript - one or more actions for each tool, in the Optional tools pack |

## Packs (147 actions with the default settings)

| Pack | Actions | Needs |
|------|---------|-------|
| Media (video & audio) | 49 | FFmpeg |
| Image | 26 | FFmpeg for WebP/HEIC/AVIF only |
| Documents | 21 | LibreOffice |
| Text & data | 17 | - |
| Archives | 5 | - |
| Core (any file) | 16 | - |
| Optional tools | 13 | each tool |

External packs from the pack folder add their own rows to these counts.

The counts come from the registry (`ActionCatalog.BuildAll`). The menu, the CLI and MCP
use the same registry for their lists. To see the packs and the tool status on your
computer, run `CtxDrop.exe deps`. For the full action list, run `CtxDrop.exe actions`.
