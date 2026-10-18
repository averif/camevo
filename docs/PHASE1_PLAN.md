# Phase 1 plan — image converter

**Status: proposal, waiting for owner approval. No production code and no dependencies yet.**
Environment: Windows 11 x64 (build 26300), .NET SDK 8.0.426. Everything below can be built and
run here. ARM64 and Windows 10 can only be checked by the owner.

Scope (SPEC section 5): the wheel, the tray app, settings for keys and output, and the image
engine for the section 2.2 matrix. No file tools, no file actions, no other formats.

Legend for API claims: ✅ = confirmed in current docs. ⚠️ = believed to exist but **not yet
verified**. I'll check each ⚠️ against the installed package's real types before writing code
against it (CLAUDE.md rule 7).

---

## 1. Solution layout and references

```
src/
  Core/            net8.0          formats, magic-byte detection, capability matrix, IConverter contracts,
                                   wheel model, output naming, job pipeline, IAllowanceGate, settings model,
                                   IWorkerClient. No UI, no Win32, no image libraries.
  Engines.Images/  net8.0          ImageMagick-based converter (+ PDF writer). Implements IConverter.
                                   Embedded policy.xml. Never touches paths; works on streams.
  Worker/          net8.0 (exe)    WheelConvt.Worker.exe: hosts Engines.Images and speaks the pipe protocol.
                                   No file-system or network code of its own.
  Native/          net8.0-windows  All P/Invoke: low-level hooks, IDropTarget, overlay window styles,
                                   monitor/DPI, job object + AppContainer launcher, safe file writer
                                   (delete-pending temp + rename), Recycle Bin. Exposes interfaces only.
  App/             net8.0-windows  WPF: tray, wheel view, notifications, settings window, .resx strings.
tests/
  Core.Tests/            net8.0          (cross-platform CI job)
  Engines.Images.Tests/  net8.0          (cross-platform CI job; fixtures + independent decoder)
  Native.Tests/          net8.0-windows  sandbox, job limits, offline proof, safe writer, crash-mid-write
  App.UITests/           net8.0-windows  FlaUI against a test host that shows the real wheel view
fixtures/images/   valid samples per input format + hostile set
docs/              CONVERSION_MATRIX.md (generated), THIRD_PARTY_LICENSES.md, RUNBOOK.md, perf baseline
spike/             kept as-is for reference; not shipped, not referenced by src/
```

References (one direction only):

```
Core  ←  Engines.Images  ←  Worker
Core  ←  Native
Core, Native  ←  App          (App starts Worker.exe as a process; it never references Engines.Images)
```

App never loads ImageMagick, so a decoder bug cannot crash the UI process. The pure logic from
the spike (drag/tap detection, wheel hit-testing) moves into Core with its tests.

## 2. IConverter, the capability matrix, and the wheel

```csharp
public enum ImageFormat { Jpeg, Png, WebP, Heic, Tiff, Avif, Svg, Bmp, Pdf }

public sealed record ConversionPair(ImageFormat From, ImageFormat To, PairStatus Status, string? DisabledReason);
public enum PairStatus { Enabled, DisabledPendingDecision }   // e.g. HEIC output

public interface IConverter
{
    string Id { get; }
    IReadOnlyList<ConversionPair> Pairs { get; }               // declared data, not code paths
    Task<ConversionResult> ConvertAsync(ConversionRequest request,
                                        IProgress<ConversionProgress> progress,
                                        CancellationToken cancellationToken);
}
```

- `ConversionRequest` has the input **stream** (not a path), the detected source format, the
  target format, and a snapshot of `ConversionOptions` (quality, metadata, background colour,
  SVG size, colour handling). `ConversionResult` is the output stream plus `Notes` (e.g.
  "first frame only") or a typed `ConversionError` (§3).
- `CapabilityMatrix.Build(IEnumerable<IConverter>)` merges the declarations and throws on
  duplicate pairs. **The matrix is the only source of truth.** Wheel, docs and tests all read it.
- **Pair count:** 8 inputs × 7 outputs minus 6 identities = **50 pairs** (matches SPEC). With HEIC
  output disabled, **43 are enabled** and 7 show as "disabled pending licensing decision".
  Identity pairs (JPG→JPG) are not conversions; re-encoding is a Phase 2 "Compress" tool.
- **Wheel generation (pure, in Core):** `WheelModel.Build(selection, matrix, settings)`:
  1. Each file's format is detected by magic bytes (§6). Unknown, unsupported, folder → skipped,
     with a reason.
  2. A target appears if it is enabled for **every** remaining file whose format is different
     from the target. A file already in the target format is skipped for that target
     ("already PNG").
  3. Items appear in one fixed canonical order: JPG, PNG, WEBP, HEIC, TIFF, AVIF, PDF. Only
     enabled ones are shown.
  4. No convertible files → no segments. The hub shows the reason ("Save the file first, then
     drag it", "No supported images", "Folders aren't supported yet").
  The wheel view only renders `WheelModel`. Nothing is hard-coded.
- **docs/CONVERSION_MATRIX.md:** `MatrixDocTests.Doc_is_up_to_date` renders the markdown from
  the real registered converters and compares it with the committed file. If they differ, it
  fails with "run `dotnet test --filter MatrixDoc -e UPDATE_MATRIX_DOC=1`". With that variable
  set, the same test rewrites the file. The doc shows the generated counts (enabled / disabled /
  total) and a from×to grid.

## 3. Worker process: sandbox, limits, progress, errors

**Shape:** a small pool of `WheelConvt.Worker.exe` processes, at most `N = clamp(cores/2, 1, 4)`.
Each one is reused for successive files and replaced after any crash, timeout or limit hit.

**Launch (Native, `WorkerSandbox`):**
1. Create a **job object** with `JOBOBJECT_EXTENDED_LIMIT_INFORMATION` (✅ docs checked):
   - `JOB_OBJECT_LIMIT_PROCESS_MEMORY`: `ProcessMemoryLimit` = 2 GB (SPEC section 6 default);
   - `JOB_OBJECT_LIMIT_PROCESS_TIME`: CPU-time cap, default 60 s per file;
   - `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`: the worker dies with the app, even if the app crashes;
   - `JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION` and `JOB_OBJECT_LIMIT_ACTIVE_PROCESS` = 1
     (no child processes).
   - Wall-clock timeout (default 120 s) is enforced by the parent, which terminates the job.
2. **No network:** job objects cannot block sockets. The worker runs in an **AppContainer**
   (✅ docs: `CreateAppContainerProfile`, `SECURITY_CAPABILITIES` via
   `PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES`) with **zero capabilities**. Without the
   internetClient/privateNetwork capabilities, Windows denies all network access to the
   process. It also gets no access to the user's files, which is what we want.
   ⚠️ Whether `CreateAppContainerProfile` works without admin, and whether the .NET runtime
   starts cleanly inside an AppContainer, must be proven in slice 6. The install folder must
   grant read/execute to `ALL APPLICATION PACKAGES` (S-1-15-2-1). We own a per-user install
   folder, so we can set that ACL without admin.
   **Fallback if AppContainer fails:** job-object limits plus defence in depth (no network code
   in the engine, ImageMagick URL/delegate coders disabled, SVG fed as bytes with no base URI)
   plus the offline test below. I would tell you before falling back. It's a weaker guarantee.
3. **I/O is over anonymous pipes only.** The parent opens the input read-only
   (`FileShare.Read`) and streams its bytes to the worker. The worker streams encoded output
   back in chunks, and the parent writes it to a temp file (§6). The worker never sees a path,
   so file names cannot leak from it and cannot be used to reach other files.
4. **Protocol:** length-prefixed messages over stdin/stdout (System.Text.Json source-gen,
   which is part of the runtime). Request → `Progress(stage, fraction)` messages → `Result`
   (output chunks, notes) or `Error(code)`. Worker stderr is discarded unless opt-in debug
   logging is on.
5. **Errors are typed** (`ConversionErrorCode`): `UnsupportedFormat`, `Corrupt`, `Truncated`,
   `TooLarge` (dimension/area/page limit), `TimedOut`, `OutOfMemory` (job limit hit),
   `WorkerCrashed`, `Cancelled`, `CannotWriteOutput`, `Internal`. Each maps to a short message
   in `.resx` ("This file looks damaged.", "This image is too large to convert safely.").
   No silent catch: the worker maps library exceptions to codes, and the parent maps a dead
   worker to `WorkerCrashed` or `OutOfMemory` (from the job's limit-violation info).
6. **Inside the worker, before decoding:** read only the header with ImageMagick ping
   (⚠️ `MagickImageInfo` / `image.Ping`) and reject on width, height, area or page count over
   the limits, *before* any pixel buffer is allocated. ImageMagick `ResourceLimits` (⚠️ class
   and properties) and `policy.xml` (✅ docs) set second-level limits for memory, area, width,
   height, list-length and time.

## 4. Libraries (proposed — nothing is added until you approve)

| Need | Proposal | License | Notes |
|---|---|---|---|
| Decode/encode JPG, PNG, WebP, TIFF, AVIF, BMP; decode HEIC; rasterise SVG | **Magick.NET** (`Magick.NET-Q16-x64` + `-arm64`, or `-AnyCPU`) | Wrapper: **Apache-2.0** ✅. Native: **ImageMagick License** (Apache-2.0-style) | Supports win x64 and arm64 ✅ and targets netstandard2.0, so it runs on net8.0 ✅. Q8 vs Q16: see risks. |
| ↳ bundled delegates (from ImageMagick's Windows dependency list ✅) | libjpeg-turbo, libpng, zlib, libwebp, libtiff, **aom** (AVIF), lcms2, libxml2, freetype, harfbuzz, highway, brotli, zstd, openjpeg, jpeg-xl, OpenEXR, LibRaw … | Permissive: BSD / MIT / Zlib / IJG / libpng / FTL (FreeType is dual FTL / GPL-2; we use FTL) | aom also carries the AOMedia patent license (royalty-free). |
| ↳ HEIC decode | **libheif + libde265** (bundled in the same native DLL) | **LGPL-3.0** both | Patent note in §5. |
| ↳ SVG | **librsvg** + glib, cairo, pango, gdk-pixbuf, fribidi, pixman | **LGPL-2.1+** (cairo LGPL-2.1 / MPL-1.1) | |
| ⚠️ GPL to rule out | **FFTW (GPL-2)** and **JBIG-KIT (GPL-2)** are *optional* Windows dependencies of ImageMagick | **GPL — must not ship** | Before we adopt Magick.NET I'll confirm both are absent: check the runtime `MagickNET.Delegates`/feature string and the package's notice file. If either is linked, we stop and decide. |
| PDF output | **PDFsharp 6.x** (empira) | **MIT** ✅ | Writes one page per image at native size, with alpha as an SMask. Not used to read PDFs. Pick the exact 6.x stable version from NuGet at install time. |
| Tray icon | `System.Windows.Forms.NotifyIcon` | MIT (part of the .NET Windows Desktop runtime) | No new package. |
| Notifications | Our own small non-activating WPF window | — | Avoids the Windows App SDK / package-identity requirement of real toasts. Keyboard and screen-reader accessible. |
| Recycle Bin (Undo) | `Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(…, RecycleOption.SendToRecycleBin)` | MIT (in the runtime) | ⚠️ confirm it is in the net8.0-windows shared framework; otherwise use `IFileOperation`. |
| **Test-only** (not shipped) | **FlaUI.UIA3** | MIT | UI tests (named in CLAUDE.md). |
| | **UglyToad.PdfPig** | Apache-2.0 | Independent PDF check: page count, page size, embedded image size. |
| | **NetVips + NetVips.Native** | MIT + **LGPL-2.1** (libvips) | Independent decoder for WebP/AVIF/TIFF/PNG/JPEG, different from ImageMagick. Tests only, so the LGPL is fine. Alternative: Windows WIC, but CI may lack the WebP/AVIF extensions. ⚠️ Which formats NetVips.Native's Windows build includes needs checking. |

**Flagged GPL/AGPL:** none in the proposal. FFTW and JBIG-KIT are possible GPL components
inside the ImageMagick native build and must be checked (above). Not used: iText,
Ghostscript, x265. PDF *input* is not in Phase 1, so Ghostscript is never needed.

**LGPL obligations (libheif, libde265, librsvg, glib/cairo/pango):** these are linked into
`Magick.Native-*.dll`. That DLL is a separate, replaceable, open-source library which our app
loads dynamically. We must ship the license texts, give a written source offer or link, and not
prevent replacing the DLL. Worth a short legal check before release (Phase 7), not a blocker
for building.

## 5. HEIC

- **Phase 1 = HEIC input only.** Confirmed, matches the decision log.
- **Decode path:** worker → Magick.NET → ImageMagick HEIC coder → **libheif → libde265** (HEVC
  decode). We take the colour profile from the file (iPhone HEICs normally embed a Display P3
  ICC profile, ⚠️ to be confirmed on your real iPhone samples) and convert to sRGB (§6).
- **Patent note (please read):** HEVC is patent-encumbered. Bundling libde265 means we ship an
  HEVC decoder. libvips' own Windows builds leave libde265/x265 out for that reason ✅.
  Magick.NET's native DLL includes libde265 regardless of policy settings (disabling the coder
  doesn't remove the code). Decode-side exposure is generally lower than encoder exposure, but
  it is not zero for a paid product. **Owner decision needed** (open question Q1):
  - **D-a (proposed for building now):** ship libde265 via Magick.NET. Reliable, works on every PC.
  - **D-b:** decode HEIC with Windows' own codec (WIC + "HEIF Image Extensions" + "HEVC Video
    Extensions"). No HEVC code ships from us, but HEIC fails on PCs without the extension, so
    we'd show a message. This also means using an image library without libde265 (e.g.
    NetVips' standard build) for everything else, i.e. a different engine choice.
- **HEIC output options and risk:**

| Option | Code license | Patent exposure | Practicality |
|---|---|---|---|
| Omit (Phase 1 default) | — | none | — |
| x265 via libheif | **GPL-2** → only as a separate executable, with your approval | High (HEVC encoder royalties) | Not in Magick.NET; we'd build and bundle it |
| kvazaar via libheif | BSD-3 | High (same HEVC patents) | Not in Magick.NET; own native build |
| Windows WIC HEIF encoder + Microsoft HEVC extension | No code from us | Microsoft and the user carry the license | ⚠️ Not sure WIC can *encode* HEIF on all supported versions; needs a spike. Only works where the extension is installed |
| Recommend AVIF instead | BSD | royalty-free (AOM) | Already in the matrix |

## 6. Specific behaviours

| Topic | Plan |
|---|---|
| **Wheel near screen edges or corners** | Pure `WheelPlacement.Clamp(cursor, radius, workArea)` in Core keeps the whole ring inside the **work area of the monitor under the cursor** (`MonitorFromPoint` + ⚠️`GetMonitorInfo` rcWork, physical pixels, PMv2). If clamped, the hub sits away from the cursor and segments stay reachable. Unit tests cover all 4 corners and edges, plus monitors with negative coordinates. |
| **Drags with no file paths** | Native `IDropTarget` reads the data object **once** on the first OLE DragEnter of a wheel session and caches a `DragPayload { Files, ReadError, HasVirtualFiles, HasUrl }`, logging only the counts and HRESULT once. Empty file list → no segments, and the hub says "Save the file first, then drag it". Never reads URL/HTML formats for content and never fetches anything. Effect is always `DROPEFFECT_NONE` on the hub, and only `COPY` on enabled segments (never `MOVE`). I'd implement `IDropTarget` directly with `RegisterDragDrop` (IID `00000122-0000-0000-C000-000000000046`, ⚠️ verify) instead of WPF routed events. That fixes spike bug F3 at the root and lets us call `IDropTargetHelper` so Explorer's drag image stays visible over the wheel. |
| **Multi-file batches** | Detect all files first; build the wheel (§2). On drop: pipeline with bounded parallelism (worker pool); one progress notification with **Cancel**; per-file failures recorded, never fatal; final summary "8 converted, 1 skipped (already PNG), 1 failed (damaged)". Cancel kills the workers' jobs and deletes in-flight temp files. |
| **Naming collisions** | Pure `OutputNamer`: `<name>.<ext>`, then `<name> (1).<ext>`, `<name> (2).<ext>`, … Output never equals the input path (canonical, case-insensitive compare). The final name is claimed atomically by **rename without replace** (`MoveFileEx` without `MOVEFILE_REPLACE_EXISTING`). If another process wins the race, we take the next number. |
| **No partial outputs** | Temp file in the **target folder** (same volume, so the rename is atomic), opened with DELETE access and immediately marked **delete-on-close** via `SetFileInformationByHandle(FileDispositionInfo)`. If anything crashes, Windows removes it. On success we clear the disposition and rename via `FileRenameInfo` on the same handle. ⚠️ Clearing a pending delete and renaming on the same handle must be proven in slice 3. Fallback: hidden `.wcvt-tmp` name + a cleanup journal. |
| **Original untouched** | Inputs opened `FileAccess.Read`, `FileShare.Read`. Tests assert the original's bytes (SHA-256), size, creation time and last-write time are unchanged. (Last-access time is OS-managed and not asserted.) |
| **EXIF orientation** | `AutoOrient()` ⚠️ before encoding; the orientation tag is then reset to 1 so viewers don't rotate twice. |
| **Wide gamut → sRGB** | If the source has an ICC profile that isn't sRGB, convert pixels to sRGB (⚠️ `TransformColorSpace(ColorProfile.SRGB)`; the name may differ in v14), relative colorimetric. CMYK JPEGs without a profile use a built-in CMYK profile. Setting "Keep original colour profile" keeps pixels and ICC as-is. ⚠️ HEIC files that signal colour via NCLX instead of ICC need a real-file test. |
| **Transparency → JPG** | Flatten onto the background colour (default white, setting) before encoding. PNG, WebP, TIFF, AVIF and PDF keep alpha. Test: a semi-transparent pixel ends up at the expected blend. |
| **SVG, no external loading** | (1) The worker has no file or network access (AppContainer). (2) The SVG is passed as **bytes with no file name or base URI**, so relative `href`s cannot resolve. (3) policy.xml allows only the `SVG` coder (librsvg) and denies `MSVG`, `MVG`, `URL`, `HTTP(S)`, `FTP`, `EPHEMERAL`, `MSL`, `TEXT`, `@*` paths, and all delegates. (4) Raster size = 2048 px long side by default (setting), computed from the parsed width/height/viewBox; no size information → 2048 square. ⚠️ How Magick.NET sets the SVG raster size (density vs read-settings width/height) needs checking. SVGZ (gzip) is rejected in Phase 1. |
| **Multi-page TIFF / animated input** | → PDF: every page becomes a PDF page (page count capped by list-length, default 500). → any other target: first frame only, with the note "Only the first page was converted." Animated WebP/AVIF behave the same. |
| **Decompression bombs** | Layered: ① magic-byte detection reads only the first 4 KB; ② header ping in the worker, rejecting > 30,000 px on a side or > 250 MP area (the 100 MP requirement passes; both are settings-file constants, not UI); ③ ImageMagick `ResourceLimits` and policy.xml width/height/area/list-length/time; ④ job object 2 GB memory and CPU time; ⑤ wall-clock kill. Input file size cap 2 GB. |
| **Format detection** | JPEG `FF D8 FF`; PNG 8-byte signature; WebP `RIFF....WEBP`; TIFF `II*\0`/`MM\0*` (BigTIFF accepted); BMP `BM` + a valid DIB header size; HEIC/AVIF from the ISO-BMFF `ftyp` brands (`avif`/`avis` → AVIF; `heic`/`heix`/`heim`/`heis`/`hevc`/`hevx` → HEIC; `mif1` alone → inspect compatible brands, else unsupported); SVG = text whose first element after prolog/comments/doctype is `<svg`. The decoder is then **forced** to that format (explicit format in read settings), so a polyglot can't steer ImageMagick to another coder. |

## 7. Build order (one slice per session; each ends with check.ps1 green, a hostile review and a commit)

| Slice | Content | Tests that prove it | SPEC 5.4 |
|---|---|---|---|
| **S1 Core + detection** | New `src/Core`, `tests/Core.Tests`; `ImageFormat`, magic-byte detector, header fixtures | Every format signature; wrong extension; zero-byte; truncated header; polyglot headers; BMP false positives; SVG sniffing (BOM, comments, doctype) | AC3 (part) |
| **S2 Matrix + wheel model** | `IConverter`, `CapabilityMatrix`, `WheelModel`, `WheelPlacement`, matrix doc generator | 50 pairs / 43 enabled; duplicate detection; mixed-selection rules; "already PNG"; no-files and web-drag messages; edge/corner clamping; doc up to date | AC6 (matrix part) |
| **S3 Safe output** | `OutputNamer`, safe writer (Native), original guard | Collisions `(1)`, `(2)`; concurrent claim race; never equals input; original hash and timestamps unchanged; **child process killed mid-write leaves no file** | AC2 |
| **S4 Engine** *(needs Magick.NET + PDFsharp approval; GPL check first)* | `Engines.Images` in-process, policy.xml, all 43 enabled pairs, options | **Format matrix:** each input fixture × each valid output → decoded by an independent decoder; dimensions; alpha kept or flattened; EXIF-6 fixture upright; P3 fixture → sRGB within tolerance; multi-page TIFF → PDF page count | AC1 |
| **S5 Hostile inputs** | Hostile fixture set and error mapping | Zero-byte, truncated (each format), corrupted, wrong-extension, polyglot, bombs (huge PNG/JPEG/TIFF/HEIC declared dims, TIFF page bomb), malicious SVG (http/file href, xinclude, entity expansion, huge viewBox, script) → typed friendly error within time limits | AC3 |
| **S6 Worker + sandbox** | Worker exe, pipe protocol, job object, AppContainer | Memory hog killed → `OutOfMemory`; endless loop killed → `TimedOut`; worker crash → `WorkerCrashed`, no output; **offline proof:** hostile SVGs pointing at a local loopback listener and a canary image → listener sees 0 connections, canary pixels absent; a deliberate socket connect from the worker is denied | AC2, AC3, **AC4** |
| **S7 Pipeline + batch** | Job pipeline, worker pool, cancel, summary, `IAllowanceGate` stub, perf baseline | 1 bad in 10 → 9 succeed; cancel stops within 1 s and leaves no temp files; summary counts exact; **12 MP JPG→WebP** timed against `docs/perf-baseline.json` (fail on > 2× regression); **100 MP** converts under the 2 GB cap | AC5, AC7 |
| **S8 Native interaction** | Production hooks, tap detector, `IDropTarget` + cached payload, overlay placement | Logic unit tests; hook install/remove (incl. after a forced exception); payload read exactly once per session | AC6 (part) |
| **S9 App shell** *(needs FlaUI approval)* | Tray, single instance, wheel view from `WheelModel`, keyboard (arrows / Enter / Esc), UIA names, high contrast, reduced motion, notification window (progress, Cancel, summary, Show in folder, Undo → Recycle Bin), settings window, `.resx` | FlaUI via a test host: items match the matrix; keyboard-only operation; Esc cancels with no files created; screen-reader names; Undo sends the created outputs to the Recycle Bin | AC6 |
| **S10 Packaging** | `dotnet publish` win-x64 and win-arm64 self-contained, help page (elevated-window limitation, privacy statement), license doc complete | License check; no-GPL check on the native DLL's delegate list | AC10; AC8/AC9 manual |

After S10 I'll tell you Phase 1 is ready for your full manual test pass.

## 8. Phase 1 settings

Stored at `%APPDATA%\WheelConvt\settings.json` (no paths in logs; the output folder lives
only in this file). Defaults marked † are new proposals that need your OK (CLAUDE.md rule 10).

| Setting | Default | Options |
|---|---|---|
| Wheel key | **Shift** | Shift, Ctrl (Alt hidden until it tests clean) |
| Output location | **Next to the original** | A chosen folder |
| If the original's folder isn't writable | † **Fail that file** with "Can't save next to the original — choose an output folder in Settings" | (alternative: fall back to Pictures\WheelConvt) |
| JPG quality | **90** | 1–100 |
| WebP | **85**, lossy | 1–100; lossless toggle |
| AVIF | † **quality 60, speed "balanced"** (encoder speed 6) | quality 1–100; speed: best / balanced / fast |
| PNG | † lossless, compression level 6 | 0–9 |
| TIFF | † **LZW** | None, LZW, ZIP |
| PDF | † lossless embed (JPEG sources embedded as JPEG without recompression unless rotation is needed) | "Smaller PDF (JPEG 90)" |
| Keep metadata (EXIF/XMP) | **On** | Off strips all metadata |
| Remove location data (GPS) | † **On** (open question Q4) | Off. Removes EXIF GPS tags and XMP location |
| Colour | **Convert to sRGB** | Keep original colour profile |
| JPG background for transparency | **White** | Any colour |
| SVG size | **2048 px** long side | 256–16384 |
| Start with Windows | † **Off** (per-user Run key) | On |
| Debug logging (includes file names) | **Off** | On, with a clear warning |

No update check, crash upload or any other network feature exists in Phase 1.

## 9. Manual checks still pending

See [PHASE1_PENDING_MANUAL_CHECKS.md](PHASE1_PENDING_MANUAL_CHECKS.md). Most can be run now
with the existing spike; screen-edge behaviour is rechecked after S8.

## 10. Risks and open questions

**Open questions (your call):**
- **Q1. HEVC patent exposure of HEIC *input*** (§5): build with D-a (libde265 via Magick.NET),
  or require D-b (Windows codec, which changes the engine choice)?
- **Q2. Mixed selections:** OK with "a target shows if every convertible file supports it;
  files already in that format are skipped"?
- **Q3. Folders dropped on the wheel:** Phase 1 proposal is "skipped: Folders aren't supported
  yet" (SPEC open decision 10.4 stays open).
- **Q4. Location data default:** remove GPS by default (privacy-first), or keep it like the
  rest of the metadata?
- **Q5. Defaults marked † in §8.**
- **Q6. Test-only dependencies:** FlaUI (MIT), PdfPig (Apache-2.0), NetVips + NetVips.Native
  (MIT + LGPL-2.1) as the independent decoder.
- **Q7. HEIC fixture:** I can't create HEIC files (no encoder). Please provide 2–3 iPhone HEICs
  you own and are happy to commit (strip GPS first), or approve a sample with a clear license.

**Risks:**
1. **GPL inside the ImageMagick native DLL** (FFTW, JBIG-KIT are optional Windows deps). Checked
   before adoption; blocker if present.
2. **AppContainer + .NET runtime** may need ACL work on the install folder or may not work. The
   fallback is weaker (§3). Proven early in S6, before the UI depends on it.
3. **Q8 vs Q16 ImageMagick:** Q16 keeps 16-bit PNG/TIFF precision but doubles pixel memory
   (100 MP ≈ 800 MB RGBA). Proposal: Q16, and prove 100 MP under 2 GB in S7 (ImageMagick can
   spill to disk). If it can't, fall back to Q8 and accept 8-bit output.
4. **AVIF encode speed** (aom) is slow on big images. The perf baseline uses JPG→WebP as SPEC
   says. AVIF gets its own looser budget.
5. **HEIC colour** via NCLX instead of ICC may not convert to sRGB correctly. Needs real files.
6. **Independent decoder coverage** on CI (AVIF/WebP via WIC isn't guaranteed). Hence NetVips (Q6).
7. **CI perf flakiness:** shared runners vary. Regression check uses a generous 2× threshold.
8. **Antivirus/SmartScreen** may flag an unsigned app with global hooks. Signing is a Phase 7 decision.
9. **Elevated windows:** drags from admin apps won't work (documented limitation, help page).
10. **Delete-pending temp-file technique** (§6) is unproven; there is a fallback.
11. **LGPL compliance** for the native DLL needs notices and a source offer before release.

Sources: ImageMagick Windows dependency list (`ImageMagick/Dependencies/clone-dependencies.sh`),
Magick.NET README and `docs/Initialization.md` (coder allowlist via `ConfigurationFiles`),
ImageMagick security-policy page, Microsoft Learn (AppContainer launch;
`JOBOBJECT_EXTENDED_LIMIT_INFORMATION`), PDFsharp licensing page, libvips/build-win64-mxe
notes on excluding HEVC.
