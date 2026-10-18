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
