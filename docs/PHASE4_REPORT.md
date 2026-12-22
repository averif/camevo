# Phase 4 file conversions

See the [generated matrix](CONVERSION_MATRIX.md) for all 70 pairs. Shift during
a drag opens conversions. Ctrl opens tools. The Explorer selection shortcut uses
the same inspection path. These features work offline without FFmpeg or Office.

## What the copies retain

- Documents export readable paragraphs. DOCX, Markdown, HTML and EPUB copies
  omit rich formatting, page layout, embedded files, hyperlinks and pictures.
  RTF, zipped RTFD with TXT.rtf, text clippings containing UTF-8 plain text
  and legacy Pages ZIP files with an XML text body are input only. Modern
  Pages IWA bundles may appear as archives. No Pages output or folder import.
- Spreadsheets export cell values as text. Formulas depend on saved values.
  Styles, charts and macros are omitted. CSV and TSV use only the first sheet.
  Potential formula strings get a leading apostrophe in delimited exports.
  PDF prints wrapped rows with separators and uses the Windows Arial font.
  Check glyphs and column alignment before sharing. XLS is input only.
- Text detection uses UTF-8 or BOM-marked UTF-16. Delimited input needs at
  least two consistent rows with multiple fields. Ambiguous Markdown or a
  single CSV row may be classified as plain text.
- SRT and WebVTT retain cue text and timing. TXT strips timing and tags.
  Styling blocks and comments are omitted. Shift timing moves all cues by
  ±0.5, ±1 or ±2 seconds and rejects shifts before zero.
- ZIP, TAR and GZIP exports carry files. GZIP wraps TAR. A raw GZIP stream
  extracts as content. RAR is input only. Empty directories, permissions and
  timestamps are omitted. Use Create ZIP for arbitrary readable files. Extract
  here writes regular files into the configured destination, flattens paths
  and numbers collisions. Encrypted archives, unsafe paths and unsupported
  links are rejected. Treat extracted files as untrusted.

## Limits and recovery

Parsing runs in the restricted worker. Input and total expanded archive data
are each limited to 64 MiB. Returned results are limited to 128 MiB. Plain
text input is limited to 8 MiB. Workbook limits include 64 sheets, 200,000
cells and 500 PDF pages. Archive jobs allow up to 512 files. Create ZIP
streams sources directly, so a large created ZIP can exceed the import limits.
Files outside detection limits may only offer Create ZIP.

Each file is committed separately without overwriting an existing path.
Cancellation or a full destination discards the unfinished file. Earlier
successful extractions remain available to Undo, which skips changed files.
Media output must stay below 2 GiB and the available starting space.
Low-space tests inject budgets of zero and 128 bytes during real FLAC jobs.
They do not fill the physical disk.

## Verification

On Windows x64, scripts/check.ps1 passed 1,606 tests with no skips, including
77 UI tests, 21 local media tests, 23 local HEIC checks and the performance
check. Formatting and the dependency inventory passed. Standard and private
media x64 packages passed their self-tests. The ARM64 package was built and
its files checked on x64.

DataWorkerTests exercises every pair using generated inputs, plus round trips,
invalid archives and subtitle boundaries. DataPipelineTests covers inspection,
changed inputs, name collisions, cancellation and Undo. The packaged self-test
includes SRT to WebVTT. These checks do not establish application interoperability.

Manual checks still open on representative user files

1. Drag a DOCX, tap Shift and export EPUB. Check paragraph order in a reader.
2. Export a multi-sheet workbook to PDF and CSV. Compare sheet order, special
   characters and the first sheet's values against the original.
3. Drag two files, tap Ctrl and create a ZIP. Extract twice. Edit one result
   before Undo and confirm the edit and original files remain.
4. Shift captions by one second. Check the first and last cues in a player.
   Repeat a conversion with the Explorer shortcut and a chosen output folder.
5. On matching ARM64 hardware run the standard package self-test. Verify
   Windows 10 and 11 installations without the SDK or Office.
