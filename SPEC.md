# SPEC.md — Offline drag-and-drop file converter for Windows (Camevo)

> Read this with CLAUDE.md before doing anything. If a request conflicts with this spec, stop and ask.
> **Current phase: Phase 0 (spike), then Phase 1 (image converter). Do not build anything from later phases until told.**

## 1. Product

A Windows app that converts and processes files **entirely offline**. The user drags a file, taps a modifier key (shift), and a radial "wheel" of options appears under the cursor. They drop the file on an option and the result is created next to the original. Nothing is uploaded; no file contents or names ever leave the machine.

The product is inspired by Tangerine for Mac (tangerineformac.com). We replicate its **feature scope and interaction idea** with our own name, visuals, icons, copy, and code. Do not copy its branding, artwork, text, or assets.

Target: Windows 10 22H2 and Windows 11, x64 and ARM64, no admin rights required, self-contained install (no separate runtime).

## 2. Full feature catalog (the long-term target)

Everything below must eventually be built. The phase column says when. Only the current phase is implemented now.

### 2.1 Interaction model

| Feature | Detail | Phase |
|---|---|---|
| Drag-to-wheel | While dragging files, tap a modifier key; a wheel opens under the cursor and stays open until drop or cancel | 0–1 |
| Three wheels | **Conversions** (default Shift), **File tools** (default Ctrl), **File actions** (default Alt). Keys are user-configurable in Settings. Defaults must be validated in Phase 0 because Explorer already uses Shift/Ctrl/Alt during drags to mean move/copy/shortcut | 0–1 (conversions), later (others) |
| Tap, release, keep dragging | Wheel stays open after the key is released | 1 |
| Keyboard control | Arrow keys choose, Enter applies, Esc cancels. Switching wheels with the other modifier keys while open | 1 |
| Open format menu from selection | Select a file in Explorer, press a hotkey, and get the same menu without dragging | 2 |
| Touch support | Drag to move; hold briefly on a file before dragging to start a conversion | later |
| Mixed and multiple selections | Batch conversions; mixed types show only options valid for the selection; unsupported items are skipped with a clear report | 1 (images), expanded later |
| Folders | File actions work on folders. Conversion of a folder's contents is an open decision (see section 10) | later |
| Files with no conversions | Still show the File actions wheel | later |
| Tray app | Runs in the notification area, starts with Windows (optional), settings window | 1 |

### 2.2 Conversion options (parity target: Tangerine lists 249; our count comes from the matrix below and is generated, not hand-counted)

**Images** — inputs: JPG, PNG, WebP, HEIC, TIFF, AVIF, SVG, BMP. Outputs: JPG, PNG, WebP, HEIC, TIFF, AVIF, PDF. (SVG and BMP are input-only.) By this matrix there are 50 image conversion pairs. **Phase 1.**

**Audio** — MP3, M4A, WAV, FLAC, OGG, Opus, AIFF; WMA is input-only. **Phase 3.**

**Video** — MP4, MOV, MKV, WebM, GIF outputs; AVI and WMV are input-only; MP3 export (extract audio). **Phase 3.**

**PDF** — to DOCX, PAGES, PPTX, XLSX, JPG, PNG, EPUB, TXT, MD. All pages, images at 300 DPI. **Phase 5.**

**Documents** — DOCX, PAGES, Markdown, TXT, EPUB; RTF, RTFD, and text clippings are input-only; HTML export. **Phase 4.**

**Slides** — PPT/PPTX to PDF, JPG, PNG; PPT is input-only; PDF to PPTX. **Phase 5.**

**Spreadsheets** — XLSX, ODS, CSV, TSV; PDF export; XLS is input-only. **Phase 4.**

**Subtitles** — SRT, VTT; TXT export. **Phase 4.**

**Archives** — ZIP, TAR, GZIP; RAR is input-only. **Phase 4.**

Notes:
- **PAGES and RTFD** are Apple formats. Support is best-effort on Windows (read the embedded preview/text where possible). If fidelity is too poor, record the decision in CLAUDE.md and drop them rather than ship a bad experience.
- Format detection uses file **content (magic bytes)**, not the extension.
- Every supported input/output pair is declared in one machine-readable capability matrix; the wheel is generated from it. A test generates `docs/CONVERSION_MATRIX.md` from the code so the real count is always visible.

### 2.3 File tools (parity target: 26)

Tangerine's site names "compress, crop, trim, split, merge, and more" but does not publish all 26. This is **our proposed set of 26**; adjust before building each category.

| Category | Tools | Phase |
|---|---|---|
| Image (6) | Compress, Resize, Crop, Rotate/Flip, Strip metadata, Combine images into one PDF | 2 |
| Video (6) | Compress, Trim, Crop, Resize, Remove audio, Merge videos | 3 |
| Audio (4) | Trim, Compress (lower bitrate), Merge, Normalize volume | 3 |
| PDF (6) | Compress, Split, Merge, Extract pages, Rotate pages, Protect/unlock with password | 5 |
| Archives (2) | Extract here, Create ZIP from selection | 4 |
| Subtitles (1) | Shift timing | 4 |
| Video (1) | Extract frames | 3 |

### 2.4 File actions (6, Windows equivalents)

Semantics of Tangerine's actions are assumed from their names; confirm or redefine before building.

| Action | Windows behavior | Phase |
|---|---|---|
| Share (replaces AirDrop) | Windows Share UI / Nearby Sharing. Needs app package identity (MSIX); degrade gracefully when unpackaged | 6 |
| Float | Keep the file on a small always-on-top shelf for dragging later | 6 |
| Copy | Copy the file to a chosen folder | 6 |
| Move | Move the file to a chosen folder | 6 |
| Copy Path | Put the file's full path on the clipboard | 6 |
| Terminal | Open Windows Terminal (fallback PowerShell/cmd) at the file's folder | 6 |

File actions never consume the conversion allowance and work on folders, mixed selections, and files with no conversions.

### 2.5 Business model (later)

- Free tier with a monthly or lifetime **conversion allowance**; paid unlock removes it. All conversions go through one `IAllowanceGate` interface. Phase 1 ships a stub that always allows.
- Distribution: Microsoft Store and/or direct download. Licensing mechanism (Store purchase vs Dodo Payments license keys) is decided before Phase 7. Dodo is the payment provider if selling direct.
- Settings: wheel keys, default output folder, quality presets, startup behavior.

## 3. Architecture

Solution layout (all projects C#, .NET 10):

```
src/
  Core/            net10.0          domain types, capability matrix, job pipeline, allowance gate; NO UI, NO Win32
  Engines.Images/  net10.0          image conversion behind IConverter
  Engines.*/       net10.0          (later phases) audio/video, docs, etc.
  Native/          net10.0-windows  Win32: hooks, overlay window, OLE drop target, P/Invoke. Thin, interface-backed
  App/             net10.0-windows  WPF shell, tray icon, wheel UI, settings
tests/
  Core.Tests/ Engines.Images.Tests/ (cross-platform)   Native.Tests/ App.UITests/ (Windows only)
fixtures/images/   small sample files for every input format, incl. broken ones
docs/              CONVERSION_MATRIX.md (generated), RUNBOOK.md, THIRD_PARTY_LICENSES.md
```

Rules of the design:
- **Core and Engines target plain net10.0** so conversion logic builds and tests on any OS. Only Native and App are Windows-only.
- Engines are invoked through one interface: `IConverter` (declares supported input→output pairs and options; `ConvertAsync(request, progress, cancellationToken)`).
- Heavy or risky work (image decoding) runs in a **separate worker process** with timeouts and memory limits, so a malicious file cannot crash or take over the main app.
- The wheel's contents come from the capability matrix and the detected types of the dragged files.

## 4. Phase 0 — Interaction spike (do this first, throwaway code allowed)

Goal: prove the core trick works on real Windows before building around it.

Prove, on Windows 10 and 11:
1. Detect that a file drag is in progress (low-level mouse hook: button down plus movement past the system drag threshold).
2. Detect a **tap** of a configured modifier key (press and release without other keys) during the drag.
3. Show a transparent, topmost, **non-activating** overlay window under the cursor.
4. The overlay is an **OLE drop target** (`IDropTarget`). On `DragEnter` read the `IDataObject` to get the file paths (CF_HDROP), so the wheel's contents can be computed from the file types.
5. On drop, receive the paths.
6. Dragging normally (no tap) never changes Explorer's behavior. Cancelling leaves no side effects.
7. Test sources: Explorer, Desktop, a browser's download list, an email client; single and multi-monitor; mixed DPI (100% and 150%+).

Pass criteria: the wheel opens within 150 ms of the tap, drops deliver correct paths, and there are no crashes, stuck hooks, or stolen focus.
Known limit: hooks and drops from **elevated (admin) windows** do not work unless our app is elevated. Document this; do not work around it in v1.
Modifier conflicts: Explorer uses Shift/Ctrl/Alt during drags (move/copy/link). The spike must report which defaults are least confusing and whether the overlay's own cursor feedback overrides Explorer's.

**Fallback if the spike fails or is too unreliable:** (a) a small always-visible floating drop zone that opens the wheel on drop, and (b) an Explorer right-click "Convert to…" menu. Record the decision in CLAUDE.md.

## 5. Phase 1 — Image converter (the only feature phase to build now)

### 5.1 Scope
The wheel, the tray app, settings for keys and output behavior, and the image conversion engine for the matrix in section 2.2. Nothing else (no file tools, no file actions, no other formats).

### 5.2 Behavior requirements
- **Format detection** by magic bytes. A `.jpg` that is really PNG is treated as PNG.
- **Output location:** the source file's folder by default, or a user-chosen folder. Name is `<name>.<newext>`; on collision append ` (1)`, ` (2)`. **Never overwrite or modify the original.** Temp files are written first and renamed on success, so a crash leaves no partial output.
- **Quality settings** with sensible defaults per format (e.g. JPG 90, WebP 85, AVIF balanced) and a settings page to change them. Option to keep or strip metadata (EXIF) — default keep, except location data is a visible setting.
- **Orientation:** apply EXIF orientation so output is upright.
- **Color:** convert wide-gamut sources (e.g. iPhone Display P3 HEIC) to sRGB by default; preserve ICC profile as an option.
- **Transparency:** converting to JPG flattens onto white (configurable color); other targets keep alpha where the format supports it.
- **SVG input:** rasterize at a sensible default size (setting, e.g. 2048 px on the long side) with **no external resource loading** (no network, no local file includes).
- **Multi-frame inputs:** animated or multi-page sources (multi-page TIFF) — convert the first frame by default, with a clear note; multi-page TIFF to PDF keeps all pages.
- **Image to PDF:** one image becomes a one-page PDF at native size; multiple selected images produce one PDF per image unless the user picks "Combine" (a Phase 2 tool).
- **Batch:** multiple files convert in parallel with a bounded worker count, one progress notification with cancel, and a result summary (succeeded, skipped, failed with reasons). Per-file failures never stop the batch.
- **After conversion:** toast with "Show in folder" and "Undo" (moves created outputs to the Recycle Bin).
- **Large files:** a 100-megapixel image converts without exceeding the memory cap (see section 6) and without freezing the UI.
- **HEIC:** reading HEIC is required. **Writing HEIC needs an HEVC encoder (x265 is GPL; Windows's own HEVC codec is a separately licensed Store extension).** Default for Phase 1: ship HEIC **input only**, and make HEIC output a recorded licensing decision before enabling it.
- **Keyboard and accessibility:** the whole wheel works by keyboard; screen-reader names on items; respects high contrast and "reduce motion"; per-monitor DPI v2.

### 5.3 Libraries (proposed; confirm licenses before adding)
- Magick.NET or NetVips for decode/encode and resizing; AVIF via libavif/aom; HEIC decode via libheif (LGPL).
- PDF output: PDFsharp or QuestPDF (permissive). **Do not use iText or Ghostscript (AGPL).**
- If using ImageMagick: ship a restrictive `policy.xml` that sets resource limits (memory, disk, time, dimensions) and **disables** dangerous coders/delegates (e.g. MVG, MSL, URL fetchers, ephemeral/pipe coders).

### 5.4 Acceptance criteria for Phase 1 (each needs an automated test unless marked manual)
1. **Format matrix:** for every supported input fixture and every valid output, the conversion succeeds; the output opens with an *independent* decoder; dimensions are correct; alpha is preserved or flattened as specified; EXIF orientation is applied; wide-gamut sources land in sRGB.
2. **Never destructive:** the original's bytes and timestamp are unchanged; collisions get numbered names; a forced mid-conversion crash leaves no partial output file.
3. **Hostile inputs:** zero-byte, truncated, corrupted, wrong-extension, polyglot, decompression-bomb (huge declared dimensions), and malicious SVG fixtures all fail with a friendly message, within time and memory limits, without crashing the app. SVG fixtures that reference external files or URLs prove nothing is loaded.
4. **Offline guarantee:** an automated test runs conversions with all network access blocked and asserts no network connection attempts were made.
5. **Batch behavior:** one bad file in ten does not stop the other nine; cancel stops promptly and cleans up temp files; the summary is accurate.
6. **Wheel (UI tests where possible, otherwise manual):** opens within 150 ms of the tap; fully keyboard-operable; Esc cancels with no files created; dropping on an item converts the right files; unsupported selections show a clear message; wheel items match the capability matrix.
7. **Performance:** a 12 MP photo converts JPG→WebP in a reasonable time on a mid-range laptop (record the baseline in the repo and fail CI on large regressions); the wheel never blocks on conversion work.
8. **Install and run (manual):** installs and runs on a **clean** Windows 10 and 11 VM, x64 and ARM64, with no admin rights and no extra runtimes.
9. **Manual interaction matrix:** drags from Explorer, Desktop, browser downloads, and an email client; single and multi-monitor; mixed DPI; elevated-window limitation documented in the app's help.
10. **Licenses:** `THIRD_PARTY_LICENSES.md` lists every bundled library and its license, and no AGPL/GPL component is linked into the app.

## 6. Non-functional requirements

- **Privacy:** no telemetry by default. Crash reports are opt-in, contain no file names, paths, or contents. The only allowed network use is an update check (can be turned off) and, later, license validation. State this in the app and keep it true.
- **Security:** treat every input file as hostile. Worker process with a job object: memory cap (default 2 GB), CPU time limit, no network. Keep image libraries updated; add a CI step that flags known vulnerabilities in dependencies.
- **Resilience:** hooks are removed on exit and on crash recovery; the app never leaves the system with a stuck hook or an invisible overlay capturing mouse input.
- **Performance:** tray app idle CPU near zero and modest memory; hook callbacks do minimal work and return immediately.
- **Quality:** single-instance app, graceful shutdown, structured local logs with **no file names or paths by default** (opt-in debug logging).
- **Packaging:** self-contained, signed builds. Unsigned installers trigger SmartScreen warnings, so code-signing strategy is decided before public release (Store distribution handles signing for the Store build).

## 7. Later phases (do not start)

- **Phase 2:** Image tools (6) and the "open menu from selection" hotkey.
- **Phase 3:** Audio and video conversions and tools (ffmpeg, LGPL build, run as a worker process).
- **Phase 4:** Archives, spreadsheets, documents, subtitles.
- **Phase 5:** PDF and slides conversions and PDF tools (hardest fidelity; may need a heavier engine, decide then).
- **Phase 6:** File actions wheel (6), touch support, folders.
- **Phase 7:** Allowance, licensing, payments, installer, updater, signing, Store submission, legal pages.

## 8. Out of scope

Any network or cloud conversion, accounts, sync, AI features, macOS/Linux versions, and any use of Tangerine's name, artwork, icons, or text.

## 9. Things the owner must do (not the AI)

- Test on real Windows 10 and 11 machines and VMs, including ARM64 if available.
- Read the hook, overlay, and worker-process code line by line.
- Decide HEIC output licensing, code signing, and the licensing/payment route.
- Terms of service, privacy policy, and refund policy before taking money; Dodo business verification and tax questions with a CA if selling direct from India.

## 10. Open decisions (record answers in CLAUDE.md's decision log)

1. Product name selected as Camevo. Final visual identity and name clearance remain open.
2. Default modifier keys after Phase 0 results.
3. HEIC output: ship, omit, or use a licensed encoder.
4. Behavior of dragging a **folder** onto the Conversions wheel (convert contained supported files, or file actions only).
5. Free allowance size and pricing.
6. Whether to keep PAGES/RTFD support.