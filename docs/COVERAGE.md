# Format & Action Coverage

_CtxDrop makes this file from its action catalog. Do not edit it by hand. To make it again, run
`dotnet run --project tools/CoverageGen` on Windows. The tiers tell what a user must install.
They do not tell what is in the download: **all packs are in the one executable, and all packs
are on by default**._

| Tier | Requirement | What it gives |
|------|-------------|---------------|
| **0 - Native** | Only CtxDrop | Operations on any file, ZIP/TAR, hashes, text/data changes, PNG/JPEG/BMP/GIF/TIFF image operations, images to PDF |
| **1 - FFmpeg** | One-click install (~114 MB, a known build with a hash check) | Video and audio conversion, WebP/HEIC/AVIF stills, extract frames/audio, compress/trim/resize/normalize |
| **2 - LibreOffice** | Install LibreOffice (~350 MB; CtxDrop never downloads it) | Word/Excel/PowerPoint/OpenDocument/RTF conversions and document compare |
| **3 - Optional tools** | Each tool separately; CtxDrop finds the tools that are installed | One or more actions for each tool, in the Optional tools pack |

## Packs (292 registered IDs with the default settings)

| Pack | Id | Actions | Needs |
|------|----|---------|-------|
| Core (any file) | `core` | 28 | - |
| Media (video & audio) | `media` | 62 | FFmpeg, Tesseract OCR, whisper.cpp (local model required) (some actions) |
| Image | `image` | 41 | FFmpeg (some actions) |
| Documents | `docs` | 35 | LibreOffice (some actions) |
| Text & data | `text` | 102 | FFmpeg (some actions) |
| Archives | `archives` | 8 | - |
| Optional tools | `optional` | 16 | ImageMagick, 7-Zip, Pandoc, Tesseract OCR, ExifTool, Poppler (pdftotext/pdftoppm), Calibre (ebook tools), Ghostscript |

External packs from the pack folder, custom actions and saved chains add their own actions to
these counts. The counts come from the registry (`ActionCatalog.BuildAll`). Aliases count as separate IDs, not separate menu entries.
A registered ID does not guarantee that its tool is installed, that it applies to a specific
file, or that it has been tested end to end. Run `CtxDrop.exe actions <paths>` for target-specific
action discovery and `CtxDrop.exe deps` for local tool status.

## Actions

Extensions are catalog hints. Some native actions inherit pack-wide hints; the
selection rules and file content checks determine actual targets.

| Id | Action | Pack | Needs | Extension hints |
|----|--------|------|-------|------------|
| `archive.extract` | Extract here | archives | - | .zip .7z .rar .gz .tgz .tar .bz2 .xz .cbz |
| `archive.extracttar` | Extract here | archives | - | .zip .7z .rar .gz .tgz .tar .bz2 .xz .cbz |
| `archive.list` | Copy list of contents | archives | - | .zip .7z .rar .gz .tgz .tar .bz2 .xz .cbz |
| `archive.tar.browse` | Browse TAR contents | archives | - | .tar |
| `archive.tar.zip` | Convert TAR to ZIP | archives | - | .tar |
| `archive.zip.browse` | Browse ZIP and select files | archives | - | .zip |
| `archive.zip.tar` | Convert ZIP to TAR | archives | - | .zip |
| `comic.extract` | Extract comic pages | archives | - | .zip .7z .rar .gz .tgz .tar .bz2 .xz .cbz |
| `checksum.verify` | Verify checksums | core | - | * |
| `context.bundle` | Extract a context bundle… | core | - | * |
| `context.bundle.schema` | Export context schema… | core | - | * |
| `context.bundle.search` | Search context bundle… | core | - | * |
| `file.checksum` | Checksum… | core | - | * |
| `file.context.json` | Extract context (JSON) | core | - | * |
| `file.context.md` | Extract context (Markdown) | core | - | * |
| `file.copyname` | Copy name | core | - | * |
| `file.copypath` | Copy path | core | - | * |
| `file.copyquoted` | Copy as quoted path | core | - | * |
| `file.dupes` | Find duplicate files | core | - | * |
| `file.encode` | Encode or decode… | core | - | * |
| `file.font.metadata` | Inspect font | core | - | .ttf .otf |
| `file.hash` | SHA-256 hash | core | - | * |
| `file.lnk.metadata` | Inspect Windows shortcut | core | - | .lnk |
| `file.manifest` | Save checksum file (.sha256) | core | - | * |
| `file.msi.summary` | Inspect MSI package | core | - | .msi |
| `file.openwith` | Open with… | core | - | * |
| `file.peinfo` | Program details | core | - | * |
| `file.rename` | Rename… | core | - | * |
| `file.report` | Size report | core | - | * |
| `file.reveal` | Show in Explorer | core | - | * |
| `file.tarbz2` | Compress to .tar.bz2 | core | - | * |
| `file.targz` | Compress to .tar.gz | core | - | * |
| `file.tarxz` | Compress to .tar.xz | core | - | * |
| `file.url.metadata` | Inspect internet shortcut | core | - | .url |
| `file.zip` | Compress to .zip | core | - | * |
| `folder.compare` | Compare folders… | core | - | * |
| `doc.compare` | Compare documents… | docs | LibreOffice | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.csv` | Convert to CSV | docs | LibreOffice | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.docx` | Convert to Word (.docx) | docs | LibreOffice | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.html` | Convert to HTML | docs | LibreOffice | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.layout.local` | Read layout with local MinerU… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.odp` | Convert to OpenDocument (.odp) | docs | LibreOffice | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.ods` | Convert to OpenDocument (.ods) | docs | LibreOffice | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.odt` | Convert to OpenDocument (.odt) | docs | LibreOffice | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf` | Convert to PDF | docs | LibreOffice | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.annotations` | Export PDF comments and highlights | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.context.formvalues` | Extract context with visible form values (JSON) | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.decrypt` | Remove a PDF password… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.delete` | Delete PDF pages… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.docx.native` | Convert PDF text to Word (.docx) | docs | - | .pdf |
| `doc.pdf.embedded` | Extract embedded PDF images… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.encrypt` | Add a PDF password… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.flatten` | Flatten PDF forms (qpdf) | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.formfields` | List PDF form fields | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.html.native` | Convert PDF text to HTML | docs | - | .pdf |
| `doc.pdf.merge` | Merge PDFs | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.metadata` | Edit PDF title and author… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.ocr` | OCR PDF… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.pages` | Extract pages… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.reorder` | Reorder PDF pages… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.rotate` | Rotate PDF pages… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pdf.txt.native` | Extract PDF text (built in) | docs | - | .pdf |
| `doc.pdf.watermark.image` | Add a PNG watermark to PDF… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.pptx` | Convert to PowerPoint (.pptx) | docs | LibreOffice | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.print` | Print… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.rtf` | Convert to RTF | docs | LibreOffice | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.txt` | Convert to plain text | docs | LibreOffice | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `doc.xlsx` | Convert to Excel (.xlsx) | docs | LibreOffice | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `ebook.convert` | Convert ebook… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `ebook.cover` | Extract cover image | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `ebook.meta` | Set title and author… | docs | - | .doc .docm .docx .dot .dotx .fodp .fods .fodt .odp .ods .odt .otp .ots .ott .pdf .potx .pps .ppsx .ppt .pptm .pptx .rtf .wpd .wps .xls .xlsm .xlsx .xlt .xltx |
| `comic.build` | Make comic (.cbz) | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.adjust` | Adjust colors… | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.background.local` | Remove background with a local model… | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.blur` | Blur… | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.code.read` | Read a QR code or barcode | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.colors` | Read main colors… | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.combine` | Combine images… | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.compare` | Compare images… | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.compress` | Compress (JPG) | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.crop.aspect` | Crop to an aspect ratio… | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.fit` | Shrink to a set size… | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.fit1280` | Fit within 1280 px | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.fit1920` | Fit within 1920 px | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.flip` | Flip horizontally | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.flip.vertical` | Flip vertically | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.flipv` | Flip vertically | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.gif2mp4` | Animated GIF to MP4 | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.gray` | Black and white | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.half` | Resize to 50% | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.ico` | Make .ico icon | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.invert` | Invert colors | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.jpg` | Convert to JPG | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.logo` | Add a logo watermark… | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.ocr.umi` | Read text with local Umi-OCR | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.pdf` | Convert to PDF | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.photo` | Read photo details | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.png` | Convert to PNG | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.resize` | Resize… | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.rot180` | Rotate 180° | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.rotate180` | Rotate 180° | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.rotccw` | Rotate 90° counter-clockwise | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.rotcw` | Rotate 90° clockwise | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.sepia` | Sepia | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.sharpen` | Sharpen… | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.square` | Pad to square | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.strip` | Strip metadata | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.thumb` | Thumbnail (256 px) | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.trim` | Trim borders | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.upscale.local` | Upscale with local Real-ESRGAN… | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.watermark` | Add watermark… | image | - | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `image.webp` | Convert to WebP | image | FFmpeg | .png .apng .jpg .jpeg .jfif .jpe .gif .bmp .dib .tif .tiff .webp .heic .heif .avif .ico |
| `audio.cue.split` | Split by cue sheet | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.denoise` | Reduce noise… | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.fade` | Fade in / out… | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.flac` | Convert to FLAC | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.join` | Join audio files | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.m4a` | Convert to M4A (AAC) | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.mono` | Convert to mono | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.mp3` | Convert to MP3 | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.normalize` | Normalize loudness | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.ogg` | Convert to OGG Vorbis | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.opus` | Convert to OPUS | media | FFmpeg | .mp3 .wav .flac .ogg .oga .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.reverse` | Reverse audio | media | FFmpeg | .wav .flac .ogg .oga .m4a .m4b .aac .wma .aif .aiff .mka .weba .opus |
| `audio.silence` | Remove silence… | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.speech` | Prepare audio for speech tools | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.speed` | Change speed… | media | FFmpeg | .wav .flac .ogg .oga .m4a .m4b .aac .wma .aif .aiff .mka .weba .opus |
| `audio.split` | Split into parts… | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.stems.local` | Separate stems with local Demucs… | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.tags` | Edit tags… | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.trim` | Trim… | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.volume` | Change volume… | media | FFmpeg | .mp3 .wav .flac .ogg .oga .m4a .m4b .aac .wma .aif .aiff .mka .weba .opus |
| `audio.wav` | Convert to WAV | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audio.waveform` | Waveform image | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audiobook.chapters` | Split into chapters | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `audiobook.merge` | Merge into audiobook | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `image.avif` | Convert to AVIF | media | FFmpeg | .png .jpg .jpeg .bmp .gif .tif .tiff .webp |
| `media.speech.subtitles` | Transcribe speech to subtitles… | media | FFmpeg | .mp3 .wav .flac .ogg .oga .opus .m4a .m4b .aac .wma .aif .aiff .mka .weba |
| `media.speech.transcript` | Transcribe speech to text. | media | whisper.cpp (local model required) | .flac .m4a .mkv .mov .mp3 .mp4 .oga .ogg .opus .wav .webm |
| `sub.convert` | Convert subtitles… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `sub.retime` | Correct subtitle timing drift… | media | - | .srt .vtt |
| `sub.shift` | Change subtitle times… | media | - | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.aac` | Extract audio (AAC) | media | FFmpeg | .mp4 .m4v .mkv .webm .mov .avi .wmv .flv .mpg .mpeg .m2ts .mts |
| `video.compress` | Compress for sharing | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.contact` | Make a scene contact sheet… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.crop.aspect` | Crop video to an aspect ratio… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.denoise` | Reduce noise | media | FFmpeg | .mp4 .m4v .mkv .webm .mov .avi .wmv .flv .mpg .mpeg .m2ts .mts |
| `video.fit` | Shrink to a set size… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.flip` | Flip video… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.frame.ocr` | Read text from one video frame | media | Tesseract OCR | .mp4 |
| `video.frames` | Extract frames… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.gif` | Make GIF | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.gif.custom` | Make GIF… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.gif.small` | Make small GIF | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.join` | Join video files | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.logo` | Add a logo to video… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.mkv` | Remux to MKV | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.mp3` | Extract audio (MP3) | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.mp4` | Convert to MP4 | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.mute` | Remove audio | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.normalize` | Normalize loudness | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.opus` | Extract audio (OPUS) | media | FFmpeg | .mp4 .m4v .mkv .webm .mov .avi .wmv .flv .mpg .mpeg .m2ts .mts |
| `video.reverse` | Reverse video | media | FFmpeg | .mp4 .m4v .mkv .webm .mov .avi .wmv .flv .mpg .mpeg .m2ts .mts |
| `video.rotate` | Rotate… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.scale` | Resize… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.scenes` | List scene changes… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.speed` | Change speed… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.still` | Save a frame as PNG… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.subs.embed` | Add subtitle track… | media | FFmpeg | .mp4 .srt .vtt |
| `video.subs.extract` | Extract subtitles | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.subtitles.burn` | Burn subtitles into video… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.trim` | Trim… | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.wav` | Extract audio (WAV) | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `video.webm` | Convert to WebM | media | FFmpeg | .mp4 .m4v .3gp .3g2 .mov .qt .mkv .webm .avi .wmv .asf .flv .mpg .mpeg .m2v .vob .m2ts .mts .ogv |
| `archive.7z` | Compress to 7Z (7-Zip) | optional | 7-Zip | * |
| `archive.extract7z` | Extract with 7-Zip | optional | 7-Zip | .7z .rar .zst .zip .tar .gz .tgz .bz2 .xz .iso |
| `doc.docx.md` | DOCX to Markdown (Pandoc) | optional | Pandoc | .docx |
| `doc.epub` | Convert to EPUB (Calibre) | optional | Calibre (ebook tools) | .mobi .azw3 .azw .docx .odt .html .htm .txt .fb2 |
| `doc.mobi` | Convert to MOBI (Calibre) | optional | Calibre (ebook tools) | .epub .azw3 .docx .odt .html .htm |
| `doc.pdf.compress` | Compress PDF (Ghostscript) | optional | Ghostscript | .pdf |
| `doc.pdf.images` | PDF to images (Poppler) | optional | Poppler (pdftotext/pdftoppm) | .pdf |
| `doc.pdf.split` | Split PDF into pages (Poppler) | optional | Poppler (pdftotext/pdftoppm) | .pdf |
| `doc.pdftotext` | PDF to text (Poppler) | optional | Poppler (pdftotext/pdftoppm) | .pdf |
| `image.exif.strip` | Strip all metadata (ExifTool) | optional | ExifTool | .jpg .jpeg |
| `image.ocr` | OCR to text (Tesseract) | optional | Tesseract OCR | .png .jpg .jpeg .tif .tiff .bmp .webp |
| `image.svg.png` | SVG to PNG (ImageMagick) | optional | ImageMagick | .svg |
| `text.html.md` | HTML to Markdown (Pandoc) | optional | Pandoc | .html .htm |
| `text.md.docx` | Markdown to DOCX (Pandoc) | optional | Pandoc | .md .markdown |
| `text.md.epub` | Markdown to EPUB (Pandoc) | optional | Pandoc | .md .markdown |
| `text.md.html` | Markdown to HTML (Pandoc) | optional | Pandoc | .md .markdown |
| `data.parquet.inspect` | Inspect Parquet schema and row counts | text | - | .parquet |
| `data.sqlite.csv` | Convert SQLite to CSV | text | - | .sqlite .sqlite3 .db |
| `data.sqlite.html` | Convert SQLite to HTML table | text | - | .sqlite .sqlite3 .db |
| `data.sqlite.json` | Convert SQLite to JSON | text | - | .sqlite .sqlite3 .db |
| `data.sqlite.jsonl` | Convert SQLite to JSON Lines | text | - | .sqlite .sqlite3 .db |
| `data.sqlite.md` | Convert SQLite to Markdown table | text | - | .sqlite .sqlite3 .db |
| `data.sqlite.tables` | List SQLite tables as JSON | text | - | .sqlite .sqlite3 .db |
| `data.sqlite.tsv` | Convert SQLite to TSV | text | - | .sqlite .sqlite3 .db |
| `data.sqlite.xlsx` | Convert SQLite to Excel (.xlsx) | text | - | .sqlite .sqlite3 .db |
| `data.sqlite.yaml` | Convert SQLite to YAML | text | - | .sqlite .sqlite3 .db |
| `doc.xlsx.csv.native` | Convert Excel to CSV | text | - | .xlsx |
| `doc.xlsx.html.native` | Convert Excel to HTML table | text | - | .xlsx |
| `doc.xlsx.json.native` | Convert Excel to JSON | text | - | .xlsx |
| `doc.xlsx.jsonl.native` | Convert Excel to JSON Lines | text | - | .xlsx |
| `doc.xlsx.md.native` | Convert Excel to Markdown table | text | - | .xlsx |
| `doc.xlsx.sqlite.native` | Convert Excel to SQLite | text | - | .xlsx |
| `doc.xlsx.tsv.native` | Convert Excel to TSV | text | - | .xlsx |
| `doc.xlsx.yaml.native` | Convert Excel to YAML | text | - | .xlsx |
| `playlist.build` | Make playlist (.m3u8) | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `playlist.copy` | Copy playlist files | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.case` | Change case… | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.code.make` | Make a QR code or barcode… | text | FFmpeg | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.code.structure` | Save code structure | text | - | .cs .js .mjs .ts .jsx .tsx .py .rb .go .rs .java .kt .c .h .cpp .hpp .cc .lua .sh .ps1 |
| `text.compare` | Compare files… | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.crlf` | Line endings: CRLF (Windows) | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.csv.html` | Convert CSV to HTML table | text | - | .csv |
| `text.csv.jsonl` | Convert CSV to JSON Lines | text | - | .csv |
| `text.csv.sqlite` | Convert CSV to SQLite | text | - | .csv |
| `text.csv.tsv` | Convert CSV to TSV | text | - | .csv |
| `text.csv.xlsx` | Convert CSV to Excel (.xlsx) | text | - | .csv |
| `text.csv.yaml` | Convert CSV to YAML | text | - | .csv |
| `text.csv2json` | Convert CSV to JSON | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.extract` | Extract… | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.filterlines` | Filter lines… | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.format` | Format text… | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.grammar.local` | Check grammar with local LanguageTool… | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.ini.json` | Convert INI to JSON | text | - | .ini |
| `text.ini.yaml` | Convert INI to YAML | text | - | .ini |
| `text.json.html` | Convert JSON to HTML table | text | - | .json |
| `text.json.ini` | Convert JSON to INI | text | - | .json |
| `text.json.jsonl` | Convert JSON to JSON Lines | text | - | .json |
| `text.json.min` | Minify JSON | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.json.pretty` | Format JSON | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.json.sqlite` | Convert JSON to SQLite | text | - | .json |
| `text.json.toml` | Convert JSON to TOML | text | - | .json |
| `text.json.tsv` | Convert JSON to TSV | text | - | .json |
| `text.json.xlsx` | Convert JSON to Excel (.xlsx) | text | - | .json |
| `text.json.yaml` | Convert JSON to YAML | text | - | .json |
| `text.json2csv` | Convert JSON to CSV | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.jsonl.csv` | Convert JSON Lines to CSV | text | - | .jsonl |
| `text.jsonl.html` | Convert JSON Lines to HTML table | text | - | .jsonl |
| `text.jsonl.json` | Convert JSON Lines to JSON | text | - | .jsonl |
| `text.jsonl.md` | Convert JSON Lines to Markdown table | text | - | .jsonl |
| `text.jsonl.sqlite` | Convert JSON Lines to SQLite | text | - | .jsonl |
| `text.jsonl.tsv` | Convert JSON Lines to TSV | text | - | .jsonl |
| `text.jsonl.xlsx` | Convert JSON Lines to Excel (.xlsx) | text | - | .jsonl |
| `text.jsonl.yaml` | Convert JSON Lines to YAML | text | - | .jsonl |
| `text.lf` | Line endings: LF (Unix) | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.lines` | Sort and clean lines… | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.lines.filter` | Keep or remove lines… | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.lines.length` | Sort lines by length… | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.links` | List links | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.md.toc` | List Markdown headings | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.notepad` | Open in Notepad | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.privacy.redact` | Hide personal details… | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.regex.replace` | Find and replace with regex… | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.srt` | Convert to SubRip (.srt) | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.stats` | Count words and lines | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.striphtml` | Strip HTML tags | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.stripmarkdown` | Strip Markdown | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.table.markdown` | Convert to Markdown table | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.tsv.csv` | Convert TSV to CSV | text | - | .tsv |
| `text.tsv.html` | Convert TSV to HTML table | text | - | .tsv |
| `text.tsv.json` | Convert TSV to JSON | text | - | .tsv |
| `text.tsv.jsonl` | Convert TSV to JSON Lines | text | - | .tsv |
| `text.tsv.md` | Convert TSV to Markdown table | text | - | .tsv |
| `text.tsv.sqlite` | Convert TSV to SQLite | text | - | .tsv |
| `text.tsv.xlsx` | Convert TSV to Excel (.xlsx) | text | - | .tsv |
| `text.tsv.yaml` | Convert TSV to YAML | text | - | .tsv |
| `text.txt.docx` | Convert TXT to Word (.docx) | text | - | .txt |
| `text.txt.html` | Convert TXT to HTML | text | - | .txt |
| `text.txt.md` | Convert TXT to Markdown | text | - | .txt |
| `text.txt.pdf` | Convert TXT to PDF | text | - | .txt |
| `text.txt.rtf` | Convert TXT to RTF | text | - | .txt |
| `text.utf8` | Convert to UTF-8 | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.vtt` | Convert to WebVTT (.vtt) | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.xml.json` | Convert XML to JSON | text | - | .xml |
| `text.xml.min` | Minify XML | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.xml.pretty` | Format XML | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.xml.yaml` | Convert XML to YAML | text | - | .xml |
| `text.yaml.csv` | Convert YAML to CSV | text | - | .yaml .yml |
| `text.yaml.html` | Convert YAML to HTML table | text | - | .yaml .yml |
| `text.yaml.ini` | Convert YAML to INI | text | - | .yaml .yml |
| `text.yaml.json` | Convert YAML to JSON | text | - | .yaml .yml |
| `text.yaml.jsonl` | Convert YAML to JSON Lines | text | - | .yaml .yml |
| `text.yaml.md` | Convert YAML to Markdown table | text | - | .yaml .yml |
| `text.yaml.min` | Minify YAML | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.yaml.pretty` | Format YAML | text | - | .txt .md .markdown .json .jsonc .jsonl .xml .csv .tsv .log .ini .cfg .conf .yaml .yml .toml .html .htm .srt .vtt |
| `text.yaml.sqlite` | Convert YAML to SQLite | text | - | .yaml .yml |
| `text.yaml.toml.via-json` | Convert YAML to TOML via JSON | text | - | .yaml .yml |
| `text.yaml.tsv` | Convert YAML to TSV | text | - | .yaml .yml |
| `text.yaml.xlsx` | Convert YAML to Excel (.xlsx) | text | - | .yaml .yml |

## Tools

| Tool | How to get it |
|------|---------------|
| FFmpeg | One-click download in CtxDrop (a known build with a hash check) |
| LibreOffice | `winget install TheDocumentFoundation.LibreOffice` |
| ImageMagick | `winget install ImageMagick.ImageMagick` |
| 7-Zip | `winget install 7zip.7zip` |
| Pandoc | `winget install JohnMacFarlane.Pandoc` |
| Tesseract OCR | `winget install UB-Mannheim.TesseractOCR` |
| ExifTool | `winget install OliverBetz.ExifTool` |
| Poppler (pdftotext/pdftoppm) | Install it, or set its path in `dependencyPaths` in config.json |
| Calibre (ebook tools) | `winget install calibre.calibre` |
| Ghostscript | `winget install ArtifexSoftware.GhostScript` |
| qpdf | Install it, or set its path in `dependencyPaths` in config.json |
| whisper.cpp (local model required) | Install it, or set its path in `dependencyPaths` in config.json |
| Umi-OCR (configured loopback HTTP service) | Install it, or set its path in `dependencyPaths` in config.json |
| MinerU 4 (local model directory required) | Install it, or set its path in `dependencyPaths` in config.json |
| Real-ESRGAN (local model directory required) | Install it, or set its path in `dependencyPaths` in config.json |
| LanguageTool command-line JAR (Java required) | Install it, or set its path in `dependencyPaths` in config.json |
| Demucs (local model repository required) | Install it, or set its path in `dependencyPaths` in config.json |
| CtxDrop optional background removal module (model required) | Install it, or set its path in `dependencyPaths` in config.json |
