# Scanned PDF evidence

The Windows menu can show an OCR hint after it opens. It does not change
the menu order, move keyboard focus, run OCR, or download tools. **OCR PDF**
keeps its existing action ID, targets, shortcut behavior, and checks for
Poppler's pdftoppm and Tesseract.

The hint distinguishes three results:

- **Image-only pages found:** every page has confirmed full-page raster
  coverage without text. The menu suggests manual OCR only if the OCR action
  can use the complete selection and its tools are available.
- **Text layer found:** every page has a verified text operation.
- **Unknown:** there was no complete check. Mixed, encrypted, malformed,
  missing, unsupported, blank, and partial-image files do not get a
  recommendation.

The initial evidence reader recognizes a small uncompressed classic PDF
profile. It checks the cross-reference table and a direct page tree, and
accepts only simple page commands. It does not decompress or render streams,
run PdfPig automatically, or invoke an external program. Compressed streams,
masks, rotated or clipped pages, incremental revisions, and more complex
text operations are unknown even when a normal PDF viewer can open them.

This is limited to four explicitly selected ordinary local PDFs, eight pages
and 4 MiB per PDF, and a shared 250-millisecond budget checked between
operations. A single filesystem call can take longer. Linked, online-only
and inaccessible files do not supply evidence. Before recommending, the
reader checks that the file has the same identity and timestamps as when it
was read. The tests use invented PDF fixtures; there is no promise to
recognize every scan or that manual OCR will succeed.
