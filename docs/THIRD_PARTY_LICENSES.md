# Third-party licenses

Every library bundled with the app must be listed here with its license. `scripts/check.ps1`
fails if a NuGet package used by a shipped project (anything under `src/` or `spike/`) is not
listed in the **Bundled** part below by its package id in backticks. It also fails if a shipped
project uses a package that is only approved in the **Build and test only** part.

Rule: no AGPL or GPL code is linked into the app (see CLAUDE.md rule 6).

## Bundled (shipped with the app)

| Package | Version | License | Notes |
|---|---|---|---|
| `Magick.NET-Q16-AnyCPU` | 14.17.2 | Apache-2.0 | Image decode/encode. Contains the native `Magick.Native-Q16-*` libraries listed below. |
| `Magick.NET.Core` | 14.17.2 | Apache-2.0 | Dependency of Magick.NET. |
| `PDFsharp` | 6.2.4 | MIT | PDF output and sandboxed editing. |
| `Microsoft.Extensions.Logging.Abstractions` | 8.0.3 | MIT | Dependency of PDFsharp. |
| `Microsoft.Extensions.DependencyInjection.Abstractions` | 8.0.2 | MIT | Dependency of PDFsharp. |
| `System.Security.Cryptography.Pkcs` | 8.0.2 | MIT | Dependency of PDFsharp; pinned directly to 8.0.2 because PDFsharp asks for 8.0.1 (GHSA-846f-f764-76mx, GHSA-2fmv-rv2c-59x7). In the .NET 10 self-contained packages the runtime's own patched copy (10.0.13) is the one shipped. |

The .NET 10 runtime and WPF are MIT (Microsoft).

The WPF target uses the Windows SDK targeting pack `Microsoft.Windows.SDK.NET.Ref`
10.0.17763.57 for desktop sharing. The packaged app includes the projections
Microsoft.Windows.SDK.NET.dll and WinRT.Runtime.dll. See the
[Microsoft Windows SDK license](https://aka.ms/WinSDKLicenseURL) and
[C#/WinRT project](https://github.com/microsoft/CsWinRT).

### Sandboxed file readers

| Package | Version | License | Purpose |
|---|---|---|---|
| `PdfPig` | 0.1.15 | Apache-2.0 | PDF text extraction in the worker |
| `bblanchon.PDFium.Win32` | 161.0.8218 | Apache-2.0 NuGet metadata, MIT build scripts, BSD-style PDFium | Windows x64 and ARM64 rendering. See the bundled third-party notices. |
| `OpenMcdf` | 3.4.0 | MPL-2.0 | Unmodified compound file reader for PPT. [Corresponding source](https://github.com/openmcdf/openmcdf/tree/687fae7286167035a2a1f2c7ab39720679a187a5) |
| `SharpCompress` | 0.50.12 | MIT | RAR input |
| `ExcelDataReader` | 3.9.0 | MIT | XLS and XLSX input |
| `RtfPipe` | 2.0.7677.4303 | MIT | Rich text extraction |
| `HtmlAgilityPack` | 1.13.1 | MIT | HTML text extraction |
| `Markdig` | 1.8.0 | BSD-2-Clause | Markdown parsing |

The package includes the upstream notices from docs/licenses. The SharpCompress
package also credits Adam Hathcock (2025). Html Agility Pack credits ZZZ Projects Inc.

### Native libraries inside Magick.NET 14.17.2 (from the package's `Notice.txt`)

The full license texts are in the package's `Notice.txt`, which must ship with the app (slice 10).

| Library | License |
|---|---|
| ImageMagick 7.1.2-32 | ImageMagick License (Apache-2.0 style) |
| aom 3.15.1 | BSD-2-Clause (+ AOMedia patent license) |
| brotli, libffi, harfbuzz, libxml2, lcms2, fontconfig, pixman, libraqm | MIT / MIT-style |
| libbzip2, zlib, zstd, libzip, libjpeg-turbo, libpng, libtiff, libwebp, openjpeg, openjph, openexr, imath, libjxl, libhwy, openh264 | BSD / Zlib / IJG / libpng / Apache-2.0 style permissive |
| freetype 2.14.3 | FreeType License (FTL), used under FTL, not GPL-2 |
| liblzma | Public domain / 0BSD |
| cairo 1.18.6 | LGPL-2.1 / MPL-1.1 |
| **libheif 1.23.5** | **LGPL-3.0** (HEIC/AVIF container) |
| **libde265 1.1.3** | **LGPL-3.0** (HEVC decoder for HEIC input; see patent risk in CLAUDE.md) |
| **librsvg 2.40.20**, libcroco, pango, glib, gdk-pixbuf, fribidi | **LGPL-2.0/2.1** (SVG rendering) |
| **liblqr 0.4.2** | **LGPL-3.0** |
| **libraw 0.22.2** | **LGPL-2.1** (or CDDL-1.0) |

**GPL check (slice 4, Magick.NET 14.17.2):** FFTW and JBIG-KIT are not in `Notice.txt`, and
their code is not in the win-x64 or win-arm64 DLLs (no `fftw_*` / `jbg_*` symbols). JBIG isn't a
registered format at runtime (`MagickNET.SupportedFormats`). x265 and kvazaar are absent too, so
there's no HEVC *encoder*. Runtime delegate list: `bzlib cairo freetype gslib heic jng jp2 jpeg
jxl lcms lqr lzma openexr pangocairo png ps raqm raw rsvg tiff webp xml zip zlib zstd`.
`gslib`/`ps` would call an externally installed Ghostscript (AGPL). Our `policy.xml` denies the
PDF/PS/EPS/XPS coders and all delegates, so it can't be reached.

**LGPL obligations (before release, Phase 7):** ship the license texts (`Notice.txt`), offer
the corresponding source (link to the Magick.NET / ImageMagick dependency sources at the shipped
versions), and keep `Magick.Native-*.dll` a separate, replaceable file.

## Build and test only (not shipped)

The optional brand asset export uses @resvg/resvg-js 2.6.2 (MPL-2.0)
from the separate brand directory. Only the rendered images ship.

| Package | License | Approved for |
|---|---|---|
| `xunit`, `xunit.runner.visualstudio` | Apache-2.0 | all test projects |
| `Microsoft.NET.Test.Sdk` | MIT | all test projects |
| `NetVips` | MIT | Engines.Images.Tests, Integration.Tests (independent decoder / fixture generator) |
| `NetVips.Native` | LGPL-3.0-or-later (libvips + deps) | Engines.Images.Tests, Integration.Tests |
| `DocumentFormat.OpenXml`, `DocumentFormat.OpenXml.Framework`, `System.IO.Packaging` | MIT | Integration.Tests (Office package validation) |
| `FlaUI.UIA3`, `FlaUI.Core` | MIT | App.UITests |
| `Interop.UIAutomationClient` | MIT (dependency of FlaUI.UIA3) | App.UITests |
| [FFmpeg-Builds ffprobe and ffmpeg n8.1.4-18-g22b33bc196, win64 LGPL](https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/autobuild-2026-12-12-12-49/ffmpeg-n8.1.4-18-g22b33bc196-win64-lgpl-8.1.zip) | LGPL-3.0-or-later as reported by `ffprobe -L` and `ffmpeg -L` | Local development, tests and the private Windows x64 preview only |

The local media build enables version 3 and disables libx264 and libx265. The video
engine uses the existing build’s libopenh264, libvpx-vp9 and GIF encoders. See the
[runbook](RUNBOOK.md) for the pinned archive and binary checks. The private preview includes the two executables, the upstream LGPL text and
[preview notice](FFMPEG_PREVIEW.md). No media tools are included in the standard
packages. Public distribution still requires review of the exact build, external
libraries, notices and corresponding source.
