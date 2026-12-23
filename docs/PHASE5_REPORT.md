# PDF and PowerPoint

The [matrix](CONVERSION_MATRIX.md) adds 14 pairs for SPEC §§2.2–2.3.
The same detection and wheel choices apply to a drag and the selection shortcut.
The app does not need Office, a cloud account or an installed PDF viewer.

## Choose a conversion with Shift

| Input | Outputs | What is retained |
|---|---|---|
| PDF | JPG, PNG | Each page rendered at 300 DPI. Names include a three-digit page number. |
| PDF | PPTX | One PNG per slide, fitted to the first page's aspect ratio. Text is part of each picture. |
| PDF | TXT, MD, DOCX, EPUB | Embedded text in page and content order. Layout, figures and images are omitted. |
| PDF | XLSX | One sheet per page, one line per row in column A. No table inference. |
| PPTX | PDF, JPG, PNG | Slide order, basic positioned text, solid fills and embedded PNG/JPEG pictures. |
| PPT | PDF, JPG, PNG | Slide text on a simple 4:3 canvas in presentation order. Original pictures and formatting are omitted. |

Image-only PDF pages have no selectable text. An entirely scanned document
returns a no-text message. For scans use an image export. Check reading order
for columns and complex scripts. Native Apple Pages export remains excluded
under the best-effort provision in SPEC §2.2.

The PowerPoint reader approximates layout. Master styles, inherited shapes,
font substitutions, groups, charts, SmartArt, embedded objects, transitions
and animation can be lost or misplaced. It does not run macros or retrieve
linked resources. Slides composed entirely of unsupported objects may appear
blank. Legacy files with no slide text are rejected.

## Choose a PDF tool with Ctrl

- **Compress PDF** applies lossless compression to unfiltered page content
  streams. It skips copies that would be at least as large as the input.
- **Split pages** creates one numbered PDF per page.
- **Merge PDFs** accepts 2–64 documents. Use the dialog to set their order.
  The first document determines the base name and default location.
- **Extract pages** accepts comma-separated page numbers and inclusive ranges,
  e.g. `3, 1-2`. Pages start at 1. Repeated and out-of-range pages fail.
- **Rotate pages** offers clockwise 90°, 180° and 270°. Leave the range blank
  for all pages or enter a range as above.
- **Password** offers Protect and Unlock on the outer ring. Protect asks for
  a new password twice and uses PDFsharp version 5 encryption with the same
  password for user and owner. Unlock opens a copy in PDFsharp Modify mode
  with the supplied owner password. Passwords travel through the private
  worker pipe and are never added to recent settings or application logs.
  Keep the protected original safe and treat an unlocked copy as sensitive.

Changes to documents can invalidate signatures and omit document-level
features such as bookmarks and interactive forms. Preserve the original.
Each destination is reserved through the existing no-overwrite output path.
A cancellation or write failure may leave earlier completed pages available
for Undo. Recycle Bin availability and unchanged-output checks still apply.

## Bounds and verification

The data worker caps input at 64 MiB including combined merge input, output
at 128 MiB, and page count at 512. Raster pages are limited to 24 megapixels
and 20,000 pixels on either axis. PPTX creation supports up to 165 pages
within the archive component budget. Workbook export supports up to 64 pages.
Other memory, time, XML and expanded ZIP limits still apply.

On 2026-12-23 the full Windows x64 check passed 1,612 tests with zero skips,
including 78 UI tests. Formatting, performance and dependency checks passed.
Both standard x64 and private x64 packages passed their self-tests. ARM64 was
built and its files checked. The tests used both Apache POI samples below.

PdfTests covers page order, compression, page ranges, owner permissions,
image dimensions and DPI, collisions, tool selection, slide order and Open XML
validation of the generated presentation. DataWorkerTests exercises all 84
data pairs. The packaged self-test runs the worker without installing hooks.

For optional sample coverage place Apache POI's [SampleShow.ppt](https://github.com/apache/poi/blob/trunk/test-data/slideshow/SampleShow.ppt)
and [SampleShow.pptx](https://github.com/apache/poi/blob/trunk/test-data/slideshow/SampleShow.pptx)
in a local folder and set WHEELCONVT_SLIDE_SAMPLES to that folder. The local
test checks both slides and excludes speaker notes. The samples stay outside
the repository and packages.

## Manual checks still open

1. Open a mixed-orientation PDF as images and a presentation. Compare page
   order, dimensions and margins. Open the deck in desktop PowerPoint.
2. Review representative PPT and PPTX exports, particularly special fonts
   and diagrams. Compare text copies against a document with columns.
3. Use each tool through Explorer. Try keyboard navigation and Esc in the
   range, password and reorder dialogs. Verify password prompts in an
   independent reader and Undo after editing one generated page.
4. Run the standard self-test on ARM64 hardware and clean Windows 10 and 11
   installs. The local x64 preview remains private.
