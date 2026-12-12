# Image, PDF and media utilities

These actions write new copies through the existing output transaction and undo runner. They do not modify the source. They work through the native Windows app and the portable runtime/CLI; external engines are discovered locally and are not bundled or downloaded by these actions.

## Images and barcodes

The new image actions crop to 16:9, 9:16, 4:3 or 1:1; rotate 180°; flip vertically; apply sepia, blur or sharpening; adjust brightness/contrast/saturation; and add a local logo. These write PNG copies using FFmpeg. Parameters accept fixed choices and finite bounded numbers, not filter expressions. Each operation validates the source dimensions (up to 64 million pixels), uses one decoding/filter thread, and has a two-minute wall limit. Decoder inputs allow only local file and pipe protocols.

`image.colors` samples 64×64 RGB pixels and writes up to 16 dominant hex colors with pixel counts. Sampling may omit small features; this is a quantized palette, not a color profile conversion or a scientific color measurement. The canonical `CtxDrop.Domain.ColorPalette` module also accepts bounded RGB24 samples directly.

`image.photo` writes only camera, lens and date fields. Location, serial numbers and arbitrary EXIF fields are excluded. Windows reads supported EXIF data in process; the portable adapter uses ffprobe's recognized tags. Missing fields produce a skip rather than invented data.

`text.code.make` converts a text file to QR, Code 128 or EAN-13 PNG using the pinned ZXing.Net library and FFmpeg. QR payloads are UTF-8 up to 2048 bytes; Code 128 accepts up to 120 printable ASCII characters; EAN-13 accepts 12 or 13 digits with checksum validation. Source text is bounded to 8 KiB and image width to 128–2048 pixels. `image.code.read` decodes a bounded RGB sample and writes text; it never opens a decoded URL or invokes its content.

## PDFs

| Action | Parameters and behavior |
| --- | --- |
| `doc.pdf.delete` | `pages`: 1-based numbers/ranges; deleting every page is refused |
| `doc.pdf.reorder` | `pages`: listed pages first, remaining pages retain their order |
| `doc.pdf.rotate` | `pages=all` or a selection; `degrees=90/180/270` |
| `doc.pdf.metadata` | Nonempty `title`/`author` replace fields; `clear_fields=none/title/author/both` explicitly clears them |
| `doc.pdf.encrypt` | `new_password_file` required; AES-256, same owner and opening password |
| `doc.pdf.decrypt` | Current owner `password_file` required |
| `doc.pdf.watermark.image` | Local `watermark_png`, `watermark_percent`, selected pages; centered PNG |
| `doc.pdf.embedded` | Extracts native JPEG or PNG-compatible embedded images to a new folder; reports unsupported codecs |
| `doc.pdf.flatten` | Local qpdf flattens form/annotation appearances into page content; unlocked PDFs only |

Managed edits use exactly PDFsharp 6.2.4 (MIT). Version 6.5.0 declares AGPL-3.0-only and is not adopted. The direct Pkcs 8.0.2 pin replaces its vulnerable transitive 8.0.1 dependency. Embedded image decoding uses the existing PdfPig reader. Inputs are capped at 64 MiB and 500 pages, edited output at 128 MiB during serialization. Embedded extraction adds 1000 images, 32 million decoded pixels and 128 MiB output limits. Unsupported image codecs can instead be handled by the existing PDF-page rendering action.

PDF parsing is in process. File/page/image/output limits and cancellation between parser operations do not bound all internal parser allocations or CPU before a library returns. They do not constitute a hostile-document sandbox.

Password parameters are **local file paths marked private**. Files must be strict UTF-8, one nonempty line, at most 4 KiB; PDF passwords additionally have a 127 UTF-8 byte limit. One trailing newline and a UTF-8 BOM are accepted. Literal passwords are not action arguments. Private paths and contents are excluded from presets/settings/history results and automatic recovery/retry; logging redacts the registered values. See [private input behavior](PRIVATE_INPUTS.md). Strings managed by .NET cannot be guaranteed erased from process memory. qpdf receives no credentials: unlock a separate copy with the managed action before flattening.

## Audio and video

The existing `audio.normalize` and `video.normalize` IDs retain the −16 LUFS default and add `loudness=-14/-16/-23`. FFmpeg's single-pass EBU R128 loudness filter targets integrated loudness with a −1.5 dB true-peak ceiling and LRA 11. Source characteristics and short clips can affect the achieved value. `audio.speech` writes 16 kHz mono, 16-bit PCM WAV.

New video actions are `video.crop.aspect` (9:16 or 1:1 centered), `video.flip` (horizontal/vertical), `video.subtitles.burn` (local UTF-8 SRT), `video.logo` (local image), `video.contact` (first 12 scene key frames in time order), and `video.scenes` (JSON scene timestamps). Picture edits re-encode an MP4 copy with H.264 and AAC. Subtitle files are copied into a private temporary working folder with a fixed filename, so paths cannot become filter syntax. A build of FFmpeg with libass is required for burned subtitles.

These media utilities require ffprobe beside FFmpeg, a known positive duration up to two hours, a source up to 4 GiB, and video within 8192 pixels per axis and 32 million pixels. Operations have a 30-minute wall limit and a two-minute inactivity limit. Generated video copies have a 4 GiB output ceiling; copies reaching that ceiling are discarded. All limits can refuse a job without changing its source. Local FFmpeg protocols are restricted to file/pipe.

Scene detection uses FFmpeg `select` with `scene_threshold=0.01…0.99` (default 0.3), and includes the initial frame. The JSON contains up to 10,000 verified timestamps and indicates when the limit is reached. Scene scores compare decoded pictures; they are not semantic scene recognition. The contact sheet uses 320×180 bounded thumbnails, preserves their proportions with padding, and does not promise one image per narrative scene.

## Verification and sources

Meaningful tests cover raw barcode round trips, filter-input rejection, owner-password restrictions, AES-256 opening/decryption behavior, metadata, page order/rotation/deletion, PNG watermark extraction, cancellation, unchanged sources and output overwrite refusal. Original local FFmpeg fixtures exercise image copies, Unicode QR PNG→TXT, all media actions, scene timestamps, speech format and measured loudness targets. An original widget form is flattened using qpdf, checked for valid syntax, preserved appearance content and removed widgets. These checks do not establish accessibility qualification or all document/codec compatibility.

Primary implementation references: [FFmpeg filters](https://ffmpeg.org/ffmpeg-filters.html), [PDFsharp encryption](https://docs.pdfsharp.net/PDFsharp/Topics/PDF-Features/Encryption.html), [PDFsharp 6.2.4 package](https://www.nuget.org/packages/PDFsharp/6.2.4), [ZXing.Net 0.16.11](https://www.nuget.org/packages/ZXing.Net/0.16.11), and [qpdf flattening](https://qpdf.readthedocs.io/en/stable/cli.html#option-flatten-annotations). Full dependency notices are retained in the repository notice file.
