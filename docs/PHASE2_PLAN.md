# Phase 2 plan: image tools, the File tools wheel, and the selection hotkey

**Status: approved by the owner on 2026-10-22, with the recommended answers to Q1–Q9.**

- Scope: SPEC 2.1 (second wheel, "open menu from selection") and SPEC 2.3, image rows only.
- Environment: everything below is planned for Windows 11 x64, the machine this session runs on.
- Some items could not be checked because they need a real screen or an Explorer window. They are
  marked **unverified**.

## 0. What I checked before writing this

| Item | How | Result |
|---|---|---|
| Magick.NET 14.17.2: `Resize`, `Crop` (with gravity), `Rotate`, `Flip`, `Flop`, `Thumbnail`, `AutoOrient` | Installed package XML docs | Exist, on `IMagickImageCreateOperations` (inherited by `IMagickImage`) |
| `Strip`, `Quantize`, `Quality`, `GetIptcProfile`/`GetXmpProfile`/`GetColorProfile`, `RemoveProfile` | Same | Exist |
| `JpegWriteDefines.Extent` (JPEG under a target size), `OptimizeCoding`, `SamplingFactor` | Same | Exist |
| `JpegReadDefines.Size` (decode a JPEG at 1/2, 1/4 or 1/8 scale) | Same | Exists |
| `PngWriteDefines` (`CompressionLevel`, `CompressionFilter`, `ExcludeChunks`), `WebPWriteDefines` (`Method`, `Lossless`) | Same | Exist |
| PDFsharp 6.2.4: `PageSize.A4`/`Letter`, `PdfPage.Orientation`, `XImage.FromStream`, `DrawImage(x, y, w, h)`, `Save(Stream)` | Installed package XML docs | Exist. Saving still needs a seekable stream, as in Phase 1 |
| Win32: `RegisterHotKey` with `MOD_NOREPEAT`; Shell `IShellWindows` → `IShellBrowser` → `IFolderView2.GetSelection` | Microsoft docs; not yet called from code | Documented APIs. **Unverified on Windows 11 Explorer tabs** (see risk R3) |
| Ctrl during a drag | Phase 0 report | Ctrl tap opens the wheel. **Explorer's cursor during the tap was never reported** (B1/B2) |

## 1. How tools are modelled

| Decision | Proposal |
|---|---|
| Interface | A new **`IImageTool`** in Core, next to `IConverter`. The conversion matrix is not touched, so Phase 1 can't change by accident |
| Declaration (data, not code) | `ToolDeclaration`, with these fields: `Id`; `Inputs` (the formats it accepts); `OutputRule` (same format, or PDF); `MinFiles`/`MaxFiles`; `Presets`; `HasCustom` |
| Catalogue | `ToolCatalog.Build(tools)` in Core, the counterpart of `CapabilityMatrix`. It rejects duplicate ids or presets and empty input lists |
| Tools wheel | `ToolWheelModel.Build(selection, catalog)`, the counterpart of `WheelModel`. A tool shows only if every eligible file is a valid input and the file count fits. The same mixed-selection and skip rules as Phase 1 apply |
| Presets | Declared by each tool as data, e.g. `Resize: 50%, 25%, 3840, 1920, 1280, 640, Custom…`. **No wheel items are hard-coded** |
| Docs | `docs/CONVERSION_MATRIX.md` gains a generated **"File tools"** section (tool × input format, with presets), written by the existing doc test |
| Job | `ToolJob(ToolId, Preset or custom parameters, inputs)`. Parameters are a closed set of records (`ResizeParams`, `CropParams`, …), validated in Core and again in the worker |

## 2. Getting parameters from a wheel interaction

| Option | How it works | Pros | Cons |
|---|---|---|---|
| **A. Preset ring + dialog (recommended)** | Hover a tool segment and an outer ring of presets opens. Drop on a preset, or on the tool itself for its default. "Custom…" opens a small dialog **after** the drop | Works mid-drag and by keyboard (→ into the ring). One gesture for the common cases | Two-level wheel to build; the outer ring needs room near screen edges |
| B. Always a dialog | Drop on a tool, then choose values in a dialog | Simplest to build | Every use needs a second step; slower than the wheel promises |
| C. Settings-only defaults | Each tool uses fixed values from Settings | Simplest | Not discoverable; resizing to different sizes means changing settings |

**Recommendation: A.**

- **Custom dialogs.** Resize: width, height or percent, keep aspect ratio. Compress: level or target
  size. Combine: page size, plus reorder.
- **Crop "Custom…" is a visual selector**, for a single file only. Multi-file crop offers aspect
  presets only (1:1, 4:3, 3:2, 16:9, 9:16, centred).
- **The app never decodes the image for the crop selector.** The worker returns a preview of at most
  1024 px as **raw pixels**, and the app builds a `WriteableBitmap` from them. No image decoder runs
  in the app.
- Dialogs open after the drop, so they may take focus. The wheel itself stays non-activating during
  drags.

## 3. Worker process for tools

| Item | Proposal |
|---|---|
| Sandbox | Unchanged: AppContainer with 0 capabilities, job object (2 GB, per-job CPU budget, wall clock 120 s + 1 s/MB, max 10 min), offline |
| Protocol | v2: `ToolRequest` frame, then **one or more** input streams in sequence (Combine), then one output stream. Same frame caps (1 MB JSON, `MaxDepth`); output still treated as untrusted (4 GB cap) |
| Validation | The worker re-validates every parameter, e.g. resize > 0 and within limits, crop rectangle inside the image, angle in {90, 180, 270}. Invalid parameters give a typed error, never a crash |
| Bombs: Resize | Same decode limits as Phase 1 (30000 px per side, 250 MP, 512 MB heap). For downscaling JPEGs, decode with `JpegReadDefines.Size` to cut memory and time. **The output size is checked before allocating** (≤ 30000 px per side, ≤ 250 MP); custom upscaling is limited to 4× |
| Bombs: Crop | Rectangle checked against the decoded size; the crop never allocates more than the source |
| Bombs: Combine | Images are decoded **one at a time** and freed after their page is drawn. Limits: ≤ 500 images, ≤ 2 GB total input, Phase 1 limits per image. The PDF is written to a **delete-on-close temp file in the container's own temp folder** (seekable), not to memory. The embedded-data cap is set by a measurement in slice T7 (risk R2) |
| Hostile inputs | The Phase 1 hostile fixture set runs through **every tool**, in-process and through the worker |

## 4. Output naming, originals, Undo

| Tool | Name (suffix from resources, so it can be localised) | Format |
|---|---|---|
| Compress | `photo (compressed).jpg` | Same as input |
| Resize | `photo (1920 px).jpg`, `photo (50%).jpg`, `photo (800×600).jpg` | Same |
| Crop | `photo (cropped).jpg` | Same |
| Rotate/Flip | `photo (rotated).jpg`, `photo (flipped).jpg` | Same |
| Strip metadata | `photo (no metadata).jpg` | Same |
| Combine | `<first file in order> (combined).pdf`, in the first file's folder or the chosen output folder | PDF |

- **Formats we can't write:**
  - HEIC (writing is disabled) → JPG
  - BMP → PNG
  - SVG → PNG
  - The notification says so. *(Open question Q2.)*
- **Collisions:** ` (1)`, ` (2)`, as in Phase 1, e.g. `photo (compressed) (1).jpg`. A candidate never
  equals any input path.
- **Originals:** read-only, opened as in Phase 1. Output goes to a delete-pending temp file, then an
  atomic rename that never replaces. The original-untouched tests run for every tool.
- **Undo:**
  - Tool batches use the same `BatchSummary` and `FileResult` as conversions, so the notification
    and tray Undo work unchanged.
  - Combine produces **one** `FileResult` (the PDF), linked to all its inputs. Undo recycles only
    the PDF, never an input.
  - Undo works once per batch, as now.

## 5. Behaviour of each tool

**Rules for every tool:**

- `AutoOrient` runs **first**, then the orientation records are reset to 1 (the Phase 1 rule).
- Crop rectangles and resize sizes are in **upright** coordinates, i.e. what the user sees.
- GPS is removed by default in every tool and every output format. The Phase 1 GPS tests are reused
  for each tool.
- Other metadata follows the Phase 1 setting (keep by default), except in Strip.
- ICC profile: same as Phase 1 (convert to sRGB by default, or keep the profile as an option).
- Transparency is kept where the output format supports it. JPG has none, so nothing changes there.

| Tool | Details |
|---|---|
| **Compress** | Two levels, **Smaller** (default) and **Smallest**, plus Custom (level or a target size). JPG: re-encode at 80 / 65 with optimised coding; a target size uses `Extent`. PNG: Smaller is lossless (level 9, adaptive filters, drop non-essential chunks); Smallest reduces to 256 colours with dithering (lossy). WebP: 75 / 60 (method 6); a lossless WebP stays lossless at Smaller. AVIF: 50 / 40. TIFF: lossless ZIP with predictor for both levels. **If the result isn't smaller, nothing is written** and the file is reported as "already as small as possible". Target size for WebP/AVIF: binary search on quality, at most 7 encodes. PNG/TIFF have no target size |
| **Resize** | Presets: 50%, 25%, long edge 3840/1920/1280/640. Presets **never upscale**: a file already that small is skipped with a note. Custom allows upscaling up to 4× and the limits. Lanczos filter. The aspect ratio is kept unless Custom unlocks it |
| **Crop** | Presets are centred aspect crops; Custom is the visual selector (single file). Lossy formats are re-encoded at the source's estimated quality (`Quality`). Lossless JPEG crop isn't available without a new library (Q5) |
| **Rotate/Flip** | 90° right, 90° left, 180°, flip horizontal, flip vertical, applied after `AutoOrient`. JPEG is re-encoded at the estimated source quality (small generation loss; Q5) |
| **Strip metadata** | Removes EXIF, XMP, IPTC, comments and GPS; **keeps the ICC profile** so colours don't change. Pixels are upright first, so removing the orientation tag can't turn the image sideways. **JPEG and PNG are stripped losslessly** by a small marker/chunk rewriter in Core that runs in the worker; it keeps JFIF, ICC, Adobe APP14 (needed for CMYK), iCCP, gAMA, cHRM, sRGB and pHYs. Rotated JPEGs keep a minimal EXIF with only Orientation, so their pixels aren't re-encoded. Other formats go through Magick |
| **Combine** | See section 6 |
| **Multi-frame inputs** | Multi-page TIFF: Resize, Crop, Rotate and Strip apply to **every page** (scans are the main case). Animated WebP/AVIF: **first frame only**, with the Phase 1 note. Combine: every TIFF page becomes a PDF page. *(Q3)* |

## 6. Combine images into one PDF

| Item | Proposal |
|---|---|
| Needs | ≥ 2 eligible images. Other files are skipped and reported. A damaged, cut-off or too-large image is left out and reported, and the rest are combined (owner decision 2026-10-24) |
| Order | **Natural file-name order** ("img2" before "img10"), then by full path. The drag's own order isn't reliable. "Custom…" opens a small reorder list |
| Page size | Default: **each page is its image's size** (as in Phase 1's image → PDF). Presets: **A4** and **Letter**, fitted with a 10 mm margin, each page portrait or landscape to match its image |
| Mixed orientations | Image-size pages follow each image. A4/Letter pages turn per image. Never cropped, never upscaled beyond 300 dpi |
| Image data | Same `PdfImageMode` setting as Phase 1: lossless by default, with JPEGs embedded without re-encoding |
| Limits | ≤ 500 images, ≤ 2 GB total input, Phase 1 limits per image. Time budget scales with the total MB. Above a limit: "Too many or too large images to combine; try fewer at a time" |

## 7. The "open the menu from a selected file" hotkey

| Item | Proposal |
|---|---|
| Default | **Ctrl+Alt+Space** *(Q6)*. Changeable in Settings; can be turned off |
| Registration | `RegisterHotKey` with `MOD_NOREPEAT` on a message-only window. The hooks don't change. If the combination is taken, Settings shows "This shortcut is used by another app" |
| Conflicts (known) | Ctrl+Alt can act as AltGr on some keyboard layouts; Space with AltGr types nothing on common layouts, **unverified** across layouts. PowerToys Run uses Alt+Space. Ctrl+Shift+Space is a Word shortcut, so not used. The combination is global, so it's taken from other apps too. **Only Explorer and the Desktop open the menu**; elsewhere a short tooltip says "Select files in File Explorer first" |
| Getting the selection | On a separate STA thread with a **1 s timeout** (a hung Explorer can't freeze the app): `IShellWindows` → the window whose HWND is in the foreground (the Desktop via `SWC_DESKTOP`) → `IShellBrowser` → `IFolderView2.GetSelection` → file-system paths. The result goes through the same `SelectedFile` / `WheelModel` path as a drag |
| Virtual items, folders | Not file-system items (phone, zip contents, Recycle Bin, search results without a path) → "Save the file first". Folders → "Folders aren't supported yet", as in Phase 1 |
| Opening without a drag | The wheel opens at the cursor if it's over that Explorer window, otherwise at the window's centre. **Proposal: this wheel takes focus**, like a context menu: arrows, Enter and Esc work natively, a click selects, clicking elsewhere closes it, and focus returns to Explorer. Otherwise the keys would also move Explorer's selection, because the hooks never swallow keys. *(Deviation from CLAUDE.md rule 5 for this one mode only; needs your OK, Q7)* |
| Which wheel | The hotkey opens **Conversions**. Tapping the File tools key while any wheel is open switches wheels (SPEC 2.1 "switching wheels"); the same works during drags |

### Ctrl as the File tools key: side effects to know

| # | Effect | Impact |
|---|---|---|
| C1 | While Ctrl is held over an Explorer or Desktop target, the drag becomes **Copy** ("+ Copy to"). A tap makes the cursor flicker | Cosmetic, as long as Ctrl is up before the drop. Dropping **while still holding Ctrl** over a folder copies instead of moving (normal Explorer behaviour) |
| C2 | Over our wheel we always answer Copy | The original is never moved, whatever key is held |
| C3 | Ctrl held at mouse-down in Explorer toggles that item's selection | Our tap only counts after the drag has started (verified in `InteractionController`), so a pre-drag Ctrl press never opens the wheel |
| C4 | Ctrl+Shift during a drag means "create shortcut" | A chord is never a tap (TapDetector rule), so nothing opens |
| C5 | The mouse setting "Show location of pointer when I press CTRL" shows a ripple on every Ctrl tap | Cosmetic |
| C6 | Existing users who set Conversions to Ctrl in Phase 1 | Tools then defaults to **Shift**. The two keys can never be equal (Settings validates) *(Q4)* |
| C7 | Explorer's own cursor during a tap | **Unverified** (Phase 0 B1/B2 not reported); manual check T-M3 |

## 8. Settings additions

| Setting | Default | Notes |
|---|---|---|
| File tools wheel key | Ctrl (Shift if Conversions is Ctrl) | Shift or Ctrl; must differ from the Conversions key |
| Selection hotkey | On, Ctrl+Alt+Space | Shortcut capture box with a "taken" warning |
| Compress default level | Smaller | Used when dropping on Compress itself |
| Combine page size | Image size | Image size / A4 / Letter |
| Last custom values | — | Resize, Compress target and crop aspect are remembered (not user settings) |

No Phase 1 default changes.

## 9. Libraries

**No new dependencies.** Everything uses what's already approved:

- Magick.NET 14.17.2 (Apache-2.0): tools.
- PDFsharp 6.2.4 (MIT): Combine.
- Win32 and Shell COM through P/Invoke and `ComImport` in Native: hotkey and selection.
- WPF: dialogs and the crop selector.

Considered and **not** proposed: pngquant (GPL-3.0, excluded), mozjpeg or a lossless JPEG transform
(would add a native library; ask only if Q5 needs it), oxipng (MIT, separate exe; not needed).

## 10. Build order (each slice: tests first, `check.ps1`, hostile review, commit)

| Slice | Delivers | Tests that prove it |
|---|---|---|
| T1 | Core: `IImageTool`, `ToolDeclaration`, `ToolCatalog`, `ToolWheelModel`, parameter records and validation, naming suffixes, natural sort, generated "File tools" doc section | Unit: catalogue rules, wheel eligibility for mixed selections, naming and collisions never equal to any input, parameter validation bounds, natural order; the doc stays in sync |
| T2 | Engine: Rotate/Flip and Resize | Independent decoder (NetVips): dimensions, upright pixels for all 8 orientations × outputs, alpha kept, GPS absent, ICC rule, multi-page TIFF all pages, presets never upscale, JPEG reduced-size decode |
| T3 | Engine: Crop (presets plus custom rectangle) and Compress | Crop rectangle in upright coordinates; rectangle outside the image is a typed error; Compress smaller-or-skip; JPEG `Extent` meets the target; PNG Smaller stays lossless (pixel-identical); size targets |
| T4 | Engine: Strip metadata (lossless JPEG/PNG rewriter plus Magick for the rest) | Pixels identical for JPEG/PNG; EXIF/XMP/IPTC/GPS gone (exiftool-free: our own reader plus NetVips); ICC kept; CMYK JPEG still correct; **fuzz tests of the rewriter on the hostile fixtures** |
| T5 | Worker protocol v2 (tool jobs, many inputs) | Hostile fixtures × every tool through the sandboxed worker; **offline test extended to every tool**; limit tests (bomb, 501 images, output size checked before allocating) |
| T6 | Combine to PDF | PdfPig: page count, order, page sizes (image / A4 / Letter), mixed orientations, JPEG passthrough; memory stays under the cap for a 500-image job |
| T7 | Pipeline and Undo for tools, Combine as one output; measure Combine memory, set the cap | Never destructive (bytes and timestamps) per tool; Combine Undo recycles only the PDF; batch with one bad file; cancel leaves nothing |
| T8 | App: second wheel, key switching, preset ring, Settings additions | FlaUI: the tools wheel matches the catalogue; preset ring by keyboard; Esc creates nothing; Settings rejects equal keys; screen-reader names |
| T9 | App: Custom dialogs and the crop selector (raw-pixel preview from the worker) | FlaUI: dialogs validate input; crop rectangle sent in upright coordinates; the app never loads an image decoder (architecture test) |
| T10 | Native/App: selection hotkey and Explorer selection reader | Unit: hotkey parsing and conflicts; Native: registration and clean unregistration on exit/crash; selection reader against a real Explorer window opened by the test (**may be manual-only if UIA can't drive it**) |
| T11 | Packaging, docs, Phase 2 report | `publish.ps1` + `--self-test` extended with one tool job |

**Phase 1 regression guard (runs on every slice):**

- the full Phase 1 suite unchanged: orientation 250 cases, GPS in every format, offline, never
  destructive, hostile inputs, performance;
- **a snapshot test that the conversion matrix and the Conversions wheel are unchanged.**

Stop after T5 and after T11 for a full report, as in Phase 1.

## 11. Manual test checklist (for you, after T8 and T11)

| # | Check |
|---|---|
| T-M1 | Drag from Explorer and from the Desktop, tap Ctrl: the File tools wheel shows the right tools; the preset ring opens on hover; dropping applies it |
| T-M2 | During a drag: tap Shift, then Ctrl, then Shift. The wheel switches each time; Esc closes; nothing is created |
| T-M3 | **Explorer's cursor while tapping Ctrl** over a folder, then over our wheel: what it shows; dropping on a folder without Ctrl still moves |
| T-M4 | Each tool on real photos: iPhone HEIC, sideways JPEG, transparent PNG, CMYK JPEG, multi-page TIFF scan, 50 MP panorama, huge PNG |
| T-M5 | Crop selector: drag a rectangle; Enter/Esc; the result matches what you selected; the original is unchanged |
| T-M6 | Combine 20 mixed portrait and landscape photos: order, page sizes; Undo removes only the PDF |
| T-M7 | Hotkey: select files in Explorer (incl. Windows 11 tabs and the Desktop), press it; the wheel opens; arrows/Enter/Esc; focus returns to Explorer |
| T-M8 | Hotkey with a phone or zip folder selected, a folder selected, nothing selected, another app in front |
| T-M9 | Hotkey already used by another app: Settings warns |
| T-M10 | Multi-monitor and mixed DPI (100% + 150%): wheel, preset ring, dialogs and crop selector placed and scaled right; preset ring near screen edges |
| T-M11 | High contrast, Narrator and keyboard-only for both wheels and the dialogs |
| T-M12 | Undo (notification and tray) after a tool batch and after Combine |
| T-M13 | Clean Windows 10 and 11 VM, x64 and ARM64, standard user: `--self-test` and T-M1 |

## 12. Risks and open questions

**Risks**

| # | Risk | Mitigation |
|---|---|---|
| R1 | The two-level wheel near screen edges and at high DPI gets cramped | Placement logic extended and tested; the preset ring can open inward |
| R2 | PDFsharp may keep all embedded images in memory until saved | Measure in T7; cap the embedded data so the 2 GB worker cap holds; fail with a friendly message above it |
| R3 | Windows 11 Explorer tabs share one window handle, so finding the *active* tab's selection needs care | Early spike in T10; fallback: the most recently active tab |
| R4 | A global hotkey can clash with other apps or AltGr layouts | Configurable, "taken" detection, can be turned off |
| R5 | Re-encoding JPEGs for Crop/Rotate loses a little quality | Re-encode at the estimated source quality; lossless options listed under Q5 |
| R6 | The lossless JPEG/PNG rewriter is new parsing code facing hostile files | Runs only in the sandboxed worker; strict bounds; fuzzed; falls back to Magick on anything unexpected |
| R7 | SPEC.md line 4 still says "Current phase: Phase 0 … Phase 1" | I left SPEC.md untouched; tell me if you want it updated |

**Questions for you**

| # | Question | My recommendation |
|---|---|---|
| Q1 | Parameter UX: preset ring + dialogs (A), dialogs only (B), or settings only (C)? | A |
| Q2 | Tools on HEIC/BMP/SVG: output JPG/PNG/PNG with a note, or don't offer the tool? | Output with a note |
| Q3 | Multi-frame: all TIFF pages, first frame for animations? | Yes |
| Q4 | If Conversions is already Ctrl, Tools defaults to Shift? | Yes |
| Q5 | JPEG Crop/Rotate re-encode at source quality (no new library)? | Yes, for Phase 2 |
| Q6 | Hotkey default Ctrl+Alt+Space? | Yes, or name another |
| Q7 | The hotkey wheel takes focus like a context menu (deviation from rule 5 for that mode only)? | Yes |
| Q8 | Output name suffixes as in section 4? | Yes |
| Q9 | Compress writes nothing when the result isn't smaller? | Yes |
