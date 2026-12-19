# Scanned PDF evidence

The existing **OCR PDF** action is always a manual choice and keeps the same
ID, eligibility rules and Poppler/Tesseract checks. The new policy component
does not inspect dropped PDFs, render pages, start a tool or change the menu.
It is the policy for a future optional recommendation.

The policy needs complete observations from every page of one local PDF.
For the initial recommendation, allow up to 8 pages and 4 MiB per PDF. Each
page must be positively checked for absence of real text (including invisible
OCR text) and have a raster that covers almost the whole visible page. The
caller must handle rotation, clipping, masks and page coordinates. Text on
every page returns Text layer. Incomplete checks, malformed or encrypted
files, mixed pages, blank/vector-only pages, small or uncertain raster
regions, and limits return Unknown. A positive scan result is a description
of obvious image-only layout, not proof that text is readable or OCR will
succeed.

To offer a recommendation, apply the policy only to the exact complete
selection (up to four files) and the usable `doc.pdf.ocr` menu item. Missing Poppler's
`pdftoppm` or Tesseract disables the recommendation, without adding or
removing any manual route.

## Desktop integration gate

Do not call the present PdfPig extraction routines automatically when the
menu opens. The existing routines are intentionally invoked by actions and
do not guarantee decoded-memory and time bounds for a menu probe. Do not
launch the configured Poppler executable in the background solely because
its path exists: the current locator can select a user-provided executable.

Use a strictly bounded parser or an explicitly trusted, bounded read-only
tool probe. It must have a cancellation budget, child lifetime and
output/decode limits, only inspect ordinary local files, never hydrate
placeholders, and leave files/configuration unchanged. Verify stale paths
and file identity before showing the result. Apply only the recommendation
marker after the menu is ready; do not reorder a menu under the cursor and
never start OCR automatically.

The Windows tests build real synthetic PDFs and use PdfPig only against
those known fixtures. They also exercise the actual menu model and existing
OCR action under available and unavailable dependency snapshots. They do
not qualify an automatic parser, screen interactions or running OCR on user
files.
