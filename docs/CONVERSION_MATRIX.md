# Conversion matrix

> Generated from the code by `MatrixDocTests`. Do not edit by hand.
> Regenerate: `dotnet test tests/Engines.Images.Tests --filter MatrixDoc -e UPDATE_MATRIX_DOC=1`

**43 enabled** conversion pairs, 7 declared but disabled, 50 total.

Legend: ✓ enabled · ○ declared but disabled (see notes) · blank = not declared · — same format

| From \ To | JPG | PNG | WEBP | HEIC | TIFF | AVIF | PDF |
|---|:---:|:---:|:---:|:---:|:---:|:---:|:---:|
| **JPG** | — | ✓ | ✓ | ○ | ✓ | ✓ | ✓ |
| **PNG** | ✓ | — | ✓ | ○ | ✓ | ✓ | ✓ |
| **WEBP** | ✓ | ✓ | — | ○ | ✓ | ✓ | ✓ |
| **HEIC** | ✓ | ✓ | ✓ | — | ✓ | ✓ | ✓ |
| **TIFF** | ✓ | ✓ | ✓ | ○ | — | ✓ | ✓ |
| **AVIF** | ✓ | ✓ | ✓ | ○ | ✓ | — | ✓ |
| **SVG** | ✓ | ✓ | ✓ | ○ | ✓ | ✓ | ✓ |
| **BMP** | ✓ | ✓ | ✓ | ○ | ✓ | ✓ | ✓ |

## Disabled pairs

- JPG→HEIC, PNG→HEIC, WEBP→HEIC, TIFF→HEIC, AVIF→HEIC, SVG→HEIC, BMP→HEIC: HEIC output needs an HEVC encoder; disabled until a licensing decision is recorded (SPEC 5.2).

Inputs: JPG, PNG, WEBP, HEIC, TIFF, AVIF, SVG, BMP.
Outputs: JPG, PNG, WEBP, HEIC, TIFF, AVIF, PDF.

## File tools

**6 image tools.** ✓ = accepted input · blank = not offered.

| Tool | JPG | PNG | WEBP | HEIC | TIFF | AVIF | SVG | BMP | Output | Files | Presets (default first) | Custom |
|---|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|---|---|---|---|
| **Compress** | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |   | ✓ | Same format; HEIC→JPG; BMP→PNG | 1+ | Smaller, Smallest | Yes |
| **Resize** | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | Same format; HEIC→JPG; SVG→PNG; BMP→PNG | 1+ | 1920 px, 50%, 25%, 3840 px, 1280 px, 640 px | Yes |
| **Crop** | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | Same format; HEIC→JPG; SVG→PNG; BMP→PNG | 1+ | 1:1, 4:3, 3:2, 16:9, 9:16 | Yes (one file) |
| **Rotate / Flip** | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | Same format; HEIC→JPG; SVG→PNG; BMP→PNG | 1+ | 90° right, 90° left, 180°, Flip horizontal, Flip vertical | — |
| **Strip metadata** | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |   |   | Same format; HEIC→JPG | 1+ | Strip metadata | — |
| **Combine to PDF** | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | PDF | 2–500 | Image size pages, A4 pages, Letter pages | Yes |

## Local audio wheel (Windows x64, opt-in)

49 audio conversions and 6 video extractions require verified local tools.

| Input | Outputs |
|---|---|
| MP3 | M4A, WAV, FLAC, OGG, OPUS, AIFF |
| M4A | MP3, WAV, FLAC, OGG, OPUS, AIFF |
| WAV | MP3, M4A, FLAC, OGG, OPUS, AIFF |
| FLAC | MP3, M4A, WAV, OGG, OPUS, AIFF |
| OGG | MP3, M4A, WAV, FLAC, OPUS, AIFF |
| OPUS | MP3, M4A, WAV, FLAC, OGG, AIFF |
| AIFF | MP3, M4A, WAV, FLAC, OGG, OPUS |
| WMA | MP3, M4A, WAV, FLAC, OGG, OPUS, AIFF |
| MP4 | MP3 |
| MOV | MP3 |
| MKV | MP3 |
| WEBM | MP3 |
| AVI | MP3 |
| WMV | MP3 |

### Audio tools

Merge accepts 2–16 tracks and writes one FLAC in the chosen order.

| Tool | Output | Presets (default first) |
|---|---|---|
| Trim | FLAC | First 15 s, First 30 s, First 60 s |
| Compress | MP3 | 128 kbps, 96 kbps, 64 kbps |
| Merge | FLAC | Order tracks… |
| Normalize | FLAC | −16 LUFS, −14 LUFS, −23 LUFS |

## Local video wheel (Windows x64, opt-in)

30 video conversions require verified local tools. GIF output is silent.

| Input | Outputs |
|---|---|
| MP4 | MOV, MKV, WEBM, GIF |
| MOV | MP4, MKV, WEBM, GIF |
| MKV | MP4, MOV, WEBM, GIF |
| WEBM | MP4, MOV, MKV, GIF |
| GIF | MP4, MOV, MKV, WEBM |
| AVI | MP4, MOV, MKV, WEBM, GIF |
| WMV | MP4, MOV, MKV, WEBM, GIF |

### Video tools

Merge accepts 2–16 clips and writes one MP4 in the chosen order.

| Tool | Output | Presets (default first) |
|---|---|---|
| Compress | MP4 | Smaller, Smallest |
| Trim | MP4 | First 5 s, First 15 s, First 30 s |
| Crop | MP4 | 1:1, 16:9, 9:16 |
| Resize | MP4 | 50%, 25%, 75% |
| Mute | MP4 | Remove audio |
| Frame | PNG | First frame, At 1 s, At 5 s |
| Merge | MP4 | Order clips… |

## Documents, spreadsheets, subtitles, archives, PDF and slides

84 conversion pairs. Multi-file GZIP output contains a TAR archive.

| Input | Outputs |
|---|---|
| ZIP | TAR, GZIP |
| TAR | ZIP, GZIP |
| GZIP | ZIP, TAR |
| RAR | ZIP, TAR, GZIP |
| CSV | TSV, XLSX, ODS, PDF |
| TSV | CSV, XLSX, ODS, PDF |
| XLSX | CSV, TSV, ODS, PDF |
| ODS | CSV, TSV, XLSX, PDF |
| XLS | CSV, TSV, XLSX, ODS, PDF |
| SRT | VTT, TXT |
| VTT | SRT, TXT |
| TXT | MD, DOCX, EPUB, HTML |
| MD | TXT, DOCX, EPUB, HTML |
| DOCX | TXT, MD, EPUB, HTML |
| EPUB | TXT, MD, DOCX, HTML |
| RTF | TXT, MD, DOCX, EPUB, HTML |
| RTFD | TXT, MD, DOCX, EPUB, HTML |
| TEXTCLIPPING | TXT, MD, DOCX, EPUB, HTML |
| PAGES | TXT, MD, DOCX, EPUB, HTML |
| PDF | TXT, MD, DOCX, EPUB, XLSX, PPTX, JPG, PNG |
| PPT | PDF, JPG, PNG |
| PPTX | PDF, JPG, PNG |

Tools include Create ZIP, Extract here, Shift timing, Compress PDF, Split pages, Merge PDFs, Extract pages, Rotate pages, Password.
