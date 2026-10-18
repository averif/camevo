# Local-only test fixtures

Some test files can't be committed because their license is unknown. They live in
`fixtures-local/` (git-ignored; never commit them) and their tests run only where the files exist.
`./scripts/check.ps1` runs them as a separate step and prints a clear "skipped" line when the folder
is empty (e.g. on CI).

## fixtures-local/heic/

| File | Source | License | Notes (as inspected 2026-10-18) |
|---|---|---|---|
| `classic-car.heic` | https://heic.digital/samples/ (downloaded by the owner) | **Unknown — do not commit or redistribute** | iPhone-style HEIC: 4032×3024 grid of 512 px HEVC tiles, `irot` 270° CCW + EXIF orientation 6, Display P3 ICC, 320×240 thumbnail |
| `old-safe-wall.heic` | same | same | same layout, `irot` 270° + EXIF 6 |
| `greyhounds-looking-for-a-table.heic` | same | same | same layout, `irot` 90° + EXIF 8 |

All three are upright at 3024×4032 (portrait).

To run their tests elsewhere, copy the same three files into `fixtures-local/heic/`.

Why the checks look the way they do: no independent HEVC decoder is available on the dev PC
(libvips' build has no HEVC decoder; Windows' HEIF reader needs the separately sold HEVC Video
Extensions). So the tests use libvips for the HEIC *header* (upright size, colour profile) and for
decoding every *output*; whether the picture content is the right way up (not 180°) and looks
natural is a manual check (docs/PHASE1_MANUAL_CHECKS.md, section H).
