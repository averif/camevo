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
