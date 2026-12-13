# Phase 2 report — image tools and selection hotkey

**2026-12-13 · T1–T11.** The File tools wheel offers Compress, Resize, Crop, Rotate/Flip,
Strip metadata and Combine to PDF. Shift opens Conversions and Ctrl opens File tools
by default. Tap the other key to switch wheels. The selection shortcut opens the same
wheels from Explorer. See the [plan](PHASE2_PLAN.md) and [generated matrix](CONVERSION_MATRIX.md).

## Acceptance and verification

- **Interaction.** The owner confirmed all applicable [manual checks](PHASE2_MANUAL_CHECKS.md)
  on their PC on 2026-12-13, including the custom dialogs and crop selector, shortcut fallback,
  wheel switching, displays and accessibility. K7 (unreachable presets) remains closed.
- **Files.** The tool pipeline supports batch processing, cancellation, numbered output names,
  error summaries and Undo. Combine creates one PDF and reports omitted inputs. Test coverage
  includes damaged images, oversized inputs, offline operation and the Phase 1 matrix snapshot.
- **Packaging.** The publisher checks the architecture-specific native library and runs
  the matching executable with `--self-test`. The app sends JPEG, PDF and Resize jobs through
  the packaged sandbox. Resize must return a PNG with a 2×3 header from the 1×1 input.
- **Review.** The new job reads only the embedded fixture. The app checks the returned length
  before reading the header and rejects skips or incorrect dimensions. The sandbox handles
  pixel decoding. The self-test exits before hook, overlay or tray startup and uses memory
  streams for outputs. Publishing restricts the output selector to the two supported RIDs.
- **Platform coverage.** Clean Windows 10 and 11 standard-user checks and native ARM64 execution
  remain open (T-M13). The owner’s line-by-line code review is a separate release task.
- **Known limits.** Combine sends its progress at completion and caps embedded data at 512 MiB.
  A hung Explorer can leave a waiting reader thread per shortcut press until Explorer responds
  or WheelConvt exits. See the handoff for signing and licensing issues.

## T5 checkpoint (historical)

The following counts, acceptance table and open items describe the October T5 checkpoint.
The T6–T11 results supersede its pending items.

## Slices

| Slice | Commit | Delivered |
|---|---|---|
| T1 | a34b361 | Core tool model:<br>• `IImageTool`, `ToolDeclaration`, `ToolCatalog`, `ToolWheelModel`<br>• parameter records with validation<br>• output naming with suffixes<br>• natural order for Combine<br>• the six declarations<br>• generated "File tools" section in CONVERSION_MATRIX.md<br>• Phase 1 matrix snapshot |
| T2 | df25811 | Rotate/Flip and Resize; the shared tool path (`ImageToolBase`); EXIF thumbnail removal; JPEG re-encoded at the source quality; reduced-scale JPEG decode; 1-gigapixel total cap for multi-page TIFF |
| T3 | ecd0d37 | Crop (aspect presets, upright rectangle); Compress (per-format levels, target size, kept only if smaller) |
| T4 | c5a23a5 | Strip metadata: lossless JPEG/PNG rewriter in Core, ImageMagick for the rest |
| T5 | 40b87f1 | Worker protocol v2: tool jobs with one or more inputs, skip results, limits on both sides; hostile inputs and offline test through the sandbox for every tool |

## Plan acceptance points covered so far

| Plan item | Status | Evidence |
|---|---|---|
| Tools modelled as data, nothing hard-coded (§1) | **Done** | Catalogue rules, wheel eligibility, generated doc section, snapshot that the Phase 1 conversion matrix is unchanged |
| Same sandbox and limits (§3) | **Done** | Tools run in the 0-capability AppContainer with the job object; parameters re-validated in the worker; limits checked from the header before decoding |
| Decompression-bomb protection (§3) | **Done** for 5 tools | Phase 1 bombs plus 600-page TIFF through every tool, in process and in the sandbox; 1 GP multi-page total; Resize output size checked before allocating; huge SVG raster refused |
| Naming, never overwrite (§4) | **Done in Core** | Suffix names, numbering, never equal to any input. The end-to-end file writing and Undo for tools come with the pipeline in T7 |
| Orientation applied first (§5) | **Done** | All 8 EXIF orientations, with and without XMP, for Rotate, Resize and Crop |
| GPS removed by default in every format (§5) | **Done** | Every tool × JPEG/PNG/WebP/TIFF/AVIF; kept when the setting is off, except Strip, which always removes it |
| Transparency, ICC, multi-page, animated (§5) | **Done** | Tested per tool |
| Compress behaviour per format, Q9 (§5) | **Done** | Smaller/Smallest per format, target sizes, "not smaller" skip |
| Strip metadata lossless (§5) | **Done** | Identical pixels and ICC for JPEG/PNG; about 6,000 mutated files through the rewriter |
| Offline guarantee (AC4) | **Done** for 5 tools | Listener sees no connection for every tool and format, plus a hostile SVG |
| Combine (§6) | Not started | T6 |
| Pipeline, Undo for tools (§4) | Not started | T7 |
| Wheel, preset ring, Settings (§2, §8) | Not started | T8 |
| Dialogs, crop selector (§2) | Not started | T9 |
| Hotkey (§7) | Not started | T10 |

**Test counts now:**

- Core: 315
- Engines: 624, plus 22 local HEIC tests
- Integration: 23
- UI: 16

## Bugs found by the new tests (all fixed, each with a regression test)

1. **WebP orientation:** ImageMagick's header read doesn't report a WebP's EXIF orientation. So Resize
   planned sizes from the stored shape, and sideways WebPs came out with swapped proportions.
2. **Orientation 7:** auto-orienting leaves an ImageMagick page offset that shifted crops (output
   1×1). Crop now resets it.
3. **TIFF GPS check was blind:** the Phase 1 test "GPS removed from every format" could not see GPS
   in TIFF (libvips doesn't expose it). It now reads the TIFF tags. While doing this I found that
   ImageMagick writes **no EXIF at all** into TIFF (K5, which you accepted).
4. **Huge SVG** for Resize failed as "out of memory" instead of "too large". It's now refused before
   rendering.
5. **Protocol:** tool parameters without a type name became an unhandled exception in the worker
   instead of a protocol error.

## Deviations from the plan (please confirm)

1. **PNG Compress:** no "adaptive filter" setting. The installed Magick.NET has no such value;
   ImageMagick's default filtering is used.
2. **TIFF Compress:** plain ZIP without a predictor. `TiffWriteDefines.Predictor` exists, but its
   type isn't documented, so I didn't guess.
3. **Strip metadata:**
   - It removes location even when "keep location" is set; that is the tool's purpose.
   - Rotated PNGs, and PNGs with compressed XMP or unknown critical chunks, are re-encoded instead of
     copied. That's lossless for PNG, but the PNG colour type may change.
   - Animated PNG frames are kept by the lossless path.
4. **New typed results** (with user text):
   - skips "Already this size or smaller", "Already as small as possible", "Already this shape";
   - notes "Saved as JPG or PNG…" and "Couldn't get it down to the size you chose";
   - error "These settings can't be used for this image".
5. **Combine** is refused as invalid settings until T6 builds it.

## Not verified / needs you

- **Nothing interactive yet.** No manual test is due until T8.
- **Please read `src/Core/Tools/LosslessStrip.cs` and the worker's `RunToolAsync` line by line**
  (CLAUDE.md asks you to read worker code). The rewriter parses hostile files. It runs only in the
  sandbox and is fuzz-tested, but it is new parsing code.
- **Phase 1 issue, confirmed and fixed (2026-10-24):** TIFF outputs converted from orientation-7
  JPEGs and WebPs carried the page offset from finding 2 as **YPosition 0.56 inch** (40 px at 72 dpi).
  Pixels were right; viewers that honour TIFF positions would shift the image. PNG outputs were clean.
  It is fixed for conversions and tools, and `PageOffsetTests` checks every orientation.

## Risks and open questions

| # | Item | Status |
|---|---|---|
| R2 | PDFsharp may keep all embedded images in memory until saving | Measured and capped in T6/T7 |
| R3 | Windows 11 Explorer tabs share one window handle | Spike in T10 |
| K3 | Performance test flaky on battery | Unchanged; passes on mains power |
| K6 | Smart App Control blocked an unsigned build (turned off on your PC) | Customers would likely have unsigned builds blocked: code signing (Phase 7) is likely required |
| — | HEVC patents (libde265), LGPL source offer, unsigned app | Unchanged, before release |

## T6–T10 implementation and verification history

- **T6, Combine (2026-10-24):**
  - Behaviour:
    - one image is decoded at a time;
    - pages are image-size, or A4/Letter turning per image with a 10 mm margin, never enlarged past
      300 dpi;
    - JPEGs are passed through only when upright and free of location;
    - multi-page TIFFs give every page.
  - **R2 measured:**
    - in the real sandbox (2 GB cap), 597 MB of distinct photo pages combined fine;
    - larger jobs could not be tried on this PC (each needs that much free disk for the temp PDF);
    - the cap is therefore **512 MB of embedded image data** (plus 2,000 pages, 500 inputs);
    - PDFsharp stores identical images only once.
  - **Changed at your request (2026-10-24):**
    - a damaged, cut-off, unsupported or too-large image is **left out and reported** (its position
      and reason), and the rest are combined;
    - the job fails only for job-level problems, or if no image is usable;
    - the app checks the worker's list of left-out images like everything else it sends back.
  - A full disk while writing the PDF is reported as "couldn't save", not as an internal error. This
    mapping is not covered by a test, because a full disk can't be produced in tests.
- Both packages (`artifacts/publish/win-x64`, `win-arm64`) were rebuilt with the page-offset fix.
  The x64 self-test passes; ARM64 is still unrun.

- **T7, pipeline and Undo for tools:**
  - Tools run on real files with the Phase 1 guarantees: originals read-only and byte- and
    time-identical, a hidden temp file then rename, numbered names, skips leave nothing, one bad file
    never stops the others, cancel in under 3 s with no temp files.
  - Combine is one job in natural name order. It writes one PDF named after the first included
    image, counted and undone once; left-out images are reported per file; fewer than two usable
    images skips with "Combine needs at least two images".
  - Undo recycles tool outputs, and for Combine only the PDF.
  - Combine's progress arrives only at the end (the notification jumps to done). Say if you want
    per-image progress.

- **T8, the File tools wheel:**
  - Tap Ctrl (Shift if Conversions is Ctrl) during a drag.
  - Tools sit on the inner ring; a highlighted tool shows its presets on an outer ring.
  - Drop on a tool for its default, or on a preset.
  - Keyboard: ←/→ moves, ↑ goes into the ring, ↓ back, Enter applies, Esc cancels.
  - Tapping the other key switches wheels.
  - Settings add the tools key (never the same as the Conversions key), the Compress default and
    the Combine pages.
  - Notifications say "Compress: 3 files done." or "Combined 4 images into a PDF.", with skip
    reasons.
  - **Found:** a modifier tapped while another was already held (Ctrl while holding Shift, Explorer's
    "create shortcut") counted as a tap. A tap now requires no other modifier held. This also
    tightens the Phase 1 Shift tap.
  - "Custom…" is not on the ring yet (T9).
  - **Manual checks for you:** [PHASE2_MANUAL_CHECKS.md](PHASE2_MANUAL_CHECKS.md).

- **Fix (K7, owner's manual test 2026-10-25): only the choice in line with a tool could be
  reached by mouse.** Three causes: the choices sat at the tools' own angles all round the
  circle; crossing the tool band on the way out switched tools; and the layered window let
  transparent gaps fall through, so OLE reported "drag left" and the highlight cleared.
  - Design A (approved): the fan is centred on its tool (60° per choice at most); the outer half
    of the tool band, the gap and the band keep the tool; switching happens only in the inner
    half, the centre clears; a faint backing disc behind both wheels; the highlight follows the
    pointer only when it really moved, so a still pointer never undoes an arrow-key choice.
    The wheel stays 300 DIP.
  - The drop still runs what is under the pointer (as on the Conversions wheel); Enter runs the
    keyboard choice.
  - Tests: Core pointer paths for 2, 3, 5 and 6 choices (`ToolWheelPointerTests`); real-window
    traces through the drop-target calls for every choice of every tool, at the centre and at
    every edge and corner (`ToolsWheelPointerUiTests`, 11 runs, incl. "keys survive a still
    pointer"); every choice's output name and pixel or page size through the sandbox
    (`ToolChoiceOutputTests`).
  - **Not verified:** a real mouse drag from Explorer (W12–W15, D1, D2).

- **T9: Custom dialogs and the crop selector** (plan approved 2026-10-31 with answers A–E).
  - "Custom…" is the last choice on the ring of Compress, Resize, Combine and (one file) Crop, by
    pointer and keyboard. The dialog opens only after the wheel has closed, never inside the OLE drop
    (a modal window there would hold Explorer's drag) and never mid-drag.
  - Resize: percent, longest side, or width × height. "Keep aspect ratio" = new `ResizeMode.Fit`
    (fit inside the box, either side may be empty). **Detail I chose, please confirm:** Fit never
    enlarges, like the longest-side presets; enlarging stays with percent and exact size (up to 4×).
  - Compress: level or target size; the target is greyed out with a note when any file would be
    saved as PNG or TIFF (BMP and SVG are saved as PNG).
  - Combine: page size and page order; the pipeline keeps the given order (`KeepGivenOrder`).
  - Crop selector: the worker makes an upright preview of at most 1024 px and sends raw BGRA pixels
    (protocol frames 8 and 9). The pool caps them at 4 MB and checks sizes and byte count exactly; a
    worker that lies is treated as crashed. The app has no image decoder: checked from WheelConvt.dll's
    metadata (no WPF decoder, no image library, GDI+ only to draw the tray icon, engine only for
    declarations) and at run time (no decoder assembly loaded while the selector shows a picture).
  - Multi-page TIFF: the selector shows page 1; the rectangle applies to every page; a smaller page
    fails the file with "The selected area doesn't fit this image or one of its pages."
  - Last custom values in `%LOCALAPPDATA%\WheelConvt\recent-tools.json`, numbers only.
  - **Found by the new UI tests and fixed:** typing a left/top value in the crop boxes snapped it
    back while the old width still filled the picture. Now the value just typed wins (a position
    shrinks the size, a size moves the position).
  - Changed tests (intended behaviour changes): two Crop tests now expect the new
    `CropOutsideImage` error instead of the generic one; the pointer-trace totals and the Resize
    ring names include the new "Custom…" choices; the test host's `Host.Dispose` also accepts a
    status window disabled behind a modal dialog (then kills the host as before).
  - **Not verified:** real mouse and keyboard use of the dialogs and the selector on screen, Narrator,
    high contrast, mixed DPI (section C of the manual checks).

- **T10: the selection hotkey** (plan approved 2026-11-02 with answers A–C).
  - Ctrl+Alt+Space (on by default, changeable, can be turned off) opens the Conversions wheel for
    the files selected in File Explorer or on the desktop. Registered with `RegisterHotKey` and
    `MOD_NOREPEAT` on a message-loop thread of its own (no window needed: Windows posts the press to
    that thread). If another app uses the combination, Settings refuses it and the app says so once
    at start.
  - The selection is read through the Shell's own automation objects on an STA thread with a 1 s
    limit. Windows 11 tabs: the active tab is the window's front `ShellTabWindowClass` child, matched
    through each tab's `IShellBrowser` window; failing that the visible tab; failing that the first.
    Virtual items are left out as a drag leaves them out; only virtual items → "These items aren't
    saved as files…". Zip files count as files, not folders (the Shell calls them folders).
  - The wheel takes the focus (Q7) and is driven by mouse or keys, closes after a choice, Esc,
    focus lost, or half a second without being in front; File Explorer gets the focus back after a
    choice or Esc, never after a click elsewhere.
  - **Found by the new UI tests and fixed:** closing the wheel inside Windows' "focus lost"
    notification made Windows hand the focus to the next window in line (File Explorer) instead of
    the one you clicked. It now closes just after the focus change.
  - Changed tests (intended): the settings report in two UI tests includes the shortcut; the test
    host's settings scenario can simulate "taken". Two hotkey UI tests accept whichever format or
    tool is highlighted when Enter is pressed: UI tests share your live desktop, and a real mouse
    movement over the wheel moves the highlight (as it should). Arrow-key order stays covered by
    the wheel tests.
  - Test-only: the test host brings its stand-in Explorer window to the front with AttachThreadInput
    (a real press gives the app that right; the test host gets no real press). The app never does this.
  - The real-Explorer reader test is opt-in (`WHEELCONVT_EXPLORER_TESTS=1`); it passed on this PC.
    `explorer /select` opened the folder without selecting anything on this Windows 11, so the test
    selects through the view's `SelectItem` and closes only the window or tab it opened.
  - **Not verified:** Windows 11 tabs, the Desktop, virtual folders, AltGr layouts, the
    "not in front" close (no way to make Windows refuse focus on demand in a test), real key presses
    and clicks (section H).
  - Known limit: if File Explorer hangs, each press leaves one waiting background thread behind
    until Explorer answers or WheelConvt exits.
  - **Owner's manual test (H1–H3, 2026-11-04):** Ctrl+Alt+Space was already taken by another app
    on the owner's PC. Owner decision (option C): the default stays, but when it is taken WheelConvt
    falls back to Ctrl+Alt+Shift+Space, saves it as the setting and says so once. Only the default
    falls back. Tests: `HotkeyFallbackTests` (Core), `HotkeyFallbackRegistrationTests` (Native).
  - The tray tooltip can't name the shortcut (Windows limits it to 63 characters, already used);
    the tray's Help text names it.

## T11 build and verification results

`scripts/check.ps1` passed on 2026-12-13 with .NET SDK 10.0.402. Release built with
zero errors and warnings. Formatting, performance and the bundled-license check passed.

| Suite | Passed |
|---|---:|
| Spike | 45 |
| Core | 506 |
| Native | 45 |
| Image engine | 750 |
| Integration | 45 |
| UI | 61 |
| Local HEIC (engine + sandbox) | 22 + 1 |
| Performance | 1 |
| **Total** | **1,476** |

The count is the standard check script's reported total. The optional real Explorer test
was previously run in T10. It was not enabled for this run.

| Self-contained folder | Size | Package checks | Runtime |
|---|---:|---|---|
| win-x64 | 200 MiB | Passed, PE machine 0x8664 | Published self-test passed |
| win-arm64 | 211 MiB | Passed, PE machine 0xAA64 | Requires ARM64 hardware |

PE checks covered the app, worker and native ImageMagick DLL for each package.
Both builds include license notices. These are unsigned local packages.

### Combine measurement (R2)

A separate opt-in run of `CombineSandboxMeasurement` used distinct 2000×1500 images in
the real sandbox with the production 512 MiB embedded-data cap. The 25-page output was
199 MiB (53 s) and the 50-page output was 398 MiB (95 s). The 75-page sample (roughly
598 MiB of input) returned `TooLarge` after 119 s, as expected. The earlier 597 MiB
experiment preceded this cap. The shipping limit stays at 512 MiB.
