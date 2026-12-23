# Handoff: where the project stands

Last updated 2026-12-23. Read after CLAUDE.md and SPEC.md.

## Current status

The Windows conversion wheel uses the landing page's six-sector path and
clockwise image order, filtered to enabled targets. Its empty center keeps
screen-reader announcements. Loading, error and high-contrast states retain
visible text. To inspect the WPF layout after a Release check, run
`artifacts/check/bin/App.TestHost/release/WheelConvt.App.TestHost.exe render-wheel heic artifacts/wheel-review/heic`.
The host renders only its wheel to wheel.png. Use png, tools or actions for
other layouts.

The [Camevo visual identity](../brand/README.md) supplies the Windows icon,
tray icon, Store assets and web logos. Rebuild old packages to pick it up.

**Camevo** is the new display name. Keep the WheelConvt executable, settings paths, startup IDs and Store offer token stable. The existing website ZIP predates the rename. Replace it with a verified release or Store link before launch.

**Phase 7 local implementation (2026-12-23).** See [release status](PHASE7_REPORT.md)
and [Partner Center checklist](STORE_SUBMISSION.md). Test identities are for local
verification only. Do not publish, take payment or install a test certificate.
The next release step needs the owner's Partner Center identity and reviewed
policies. Installed sandbox, checkout, upgrade and uninstall still need device tests.

**Phase 6 implementation (2026-12-23).** Alt opens File actions during
a drag or an Explorer selection session. Folder-only and non-convertible
selections default to Actions. The [file actions report](PHASE6_REPORT.md)
covers Windows transfers, the shelf, Share and physical-device checks.
The app and its UI test projects now target net10.0-windows10.0.17763.0.
File actions consume no conversion allowance.

**Phase 5 implementation (2026-12-23).** The [Phase 5 report](PHASE5_REPORT.md)
covers 14 new pairs, six PDF tools and the remaining fidelity and device checks.
The generated data matrix now contains 84 pairs. PDF and slide processing runs
inside the existing worker. The standard builds include Phase 5. Keep the
media preview private.

**Phase 4 (2026-12-22).** See [Phase 4](PHASE4_REPORT.md) for
the 70 data pairs, three tools, limits, local checks and deferred Apple variants.
Both drag and selection inspection use the sandbox worker for data. Standard builds
include images and Phases 4–5. Media remains local x64 only. Free-space checks
run before encoding and during long jobs. Outputs reaching the 2 GiB cap or
the starting free-space budget are discarded. The tests simulate low budgets
and run a real encoder without exhausting a drive.

### Private Windows x64 media preview (SPEC §§5.4, 6–7)

Use `scripts/publish.ps1 -MediaPreview` with the verified local archive. The
preview resolves its own media folder, ignores the developer override and
requires both pinned hashes. Its packaged self-test verifies FLAC and H.264
outputs. The normal x64 and ARM64 packages and CI uploads exclude both tools.
See [the runbook](RUNBOOK.md) for usage and [the notice](FFMPEG_PREVIEW.md)
for public release blockers. No distribution has been approved.

### Media validation (SPEC §§5.2, 5.4, 6–7)

Merge previously erased the time difference between tracks by resetting their
timestamps independently. It now fills leading gaps with silence or the first
frame on the input timeline. MediaTimingTests measure flash and tone onset
within one frame at 30 fps before and after conversion and on both sides of
a merge, with audio or video delayed by 300 ms. They also decode all twelve
frames of a one-second 3840×2160 SDR conversion. Sustained 4K performance,
real phone playback, variable frame rates and HDR fidelity remain unverified.

The first clip's displayed orientation determines the merge canvas. A MOV
with a 90-degree display rotation previously produced a landscape merge.
The probe reads numeric rotation side data. Core preserves the encoded size
and swaps the canvas axes for quarter turns. FFmpeg still rotates the pixels.

Local x64 tests cover a rotated MOV followed by VP9/Opus WebM, 30 minutes
of FLAC to WAV, three minutes of low-resolution MOV to MP4, and both mergers
with 16 handles and rejection of 17. These generated inputs exercise the
worker pipeline. Use the runbook for checks with real recordings.

### Local audio tools (SPEC §§2.3, 3, 6–7)

The opt-in File tools wheel offers Trim, Compress, Merge and Normalize for
audio-only selections. See the [presets](CONVERSION_MATRIX.md#audio-tools).
Compress creates MP3 only when smaller. The other tools create FLAC. Normalize
uses single-pass loudnorm. Merge shares the video order dialog and inherited
handle path for 2–16 inputs, converting to 48 kHz stereo before concatenation.
Check real playback, Explorer gestures and Undo manually using the runbook.

### Merge Videos (SPEC §§2.3, 3, 6–7)

Merge accepts 2–16 videos and opens the order dialog after the wheel closes.
The first ordered input determines the output basename, default folder and canvas.
The job writes one H.264 MP4, with AAC stereo only when at least one source has
audio. The video uses 30 fps with a maximum long edge of 1920 pixels. Mixed sizes
are padded. The 2 GiB output and worker limits still apply to the whole merge.

The parent locks and probes each clip. The Windows x64 FFmpeg worker gets only
the explicitly inherited handles through its CRT descriptor table. FFmpeg reads
the first clip on fd 0, writes on fd 1 and reads remaining clips on fd 3 onward.
Recheck this path if changing the runtime or FFmpeg build. Every source must pass
inspection before the parent commits anything. The summary tracks a single
created output for Undo. Test real phone rotation, sync at joins, long clips,
the 16-clip boundary and Explorer gestures manually before release.

### Local video tools (SPEC §2.3)

The verified local tools also enable Compress, Trim, Crop, Resize, Mute and Frame
on the File tools wheel. The [matrix](CONVERSION_MATRIX.md) lists the presets.
ToolWheelSession routes a typed VideoEdit through MediaBatchPipeline to the same
sandboxed encoder. Edits use an MP4 copy or a single PNG with a suffix. Temporary
outputs are discarded if compression is ineffective or a requested frame is missing.
The media job limits and stream selection rules below apply. Only the presets are
available. Trim keeps a prefix, Crop is centered and Frame uses fixed timestamps.
Manual Explorer checks remain in the [runbook](RUNBOOK.md).

### Local video engine

`LocalAudioTools.Open(directory).CreateVideoConverter(gate)` uses the existing
verified FFmpeg build. Keep the runtime alive during conversion as shown in the
runbook. MP4, MOV and MKV use OpenH264 and optional AAC. WebM uses VP9 and
optional Opus. GIF uses a per-frame palette without audio. The engine supports
30 declared pairs, with AVI and WMV input-only. All 30 pairs are available through the local wheel.

Audio and video share `SandboxedMediaEncoder` for the locked file handles,
probe, allowance, timeout, output checks and cancellation. Each encode runs in
its own job. The video profile is WheelConvt.Video. Only numeric stream indexes
and fixed options enter the command. Metadata and additional tracks are omitted.
The five CPU minute and ten wall minute caps can reject long or expensive jobs.
Synthetic round trips cover every output and both input-only containers. Real
phone recordings, A/V sync, HDR, long clips and ARM64 still need validation.

### Local conversion wheel

Set `WHEELCONVT_AUDIO_DIR` to the dedicated local x64 folder. Startup verifies
and locks both tools. Drag and Explorer hotkey selections share the same
background inspector with at most two probes running per selection. The menu
uses the [declared pairs](CONVERSION_MATRIX.md). Audio plus video with sound
offers MP3. Silent video and GIF offer video targets without MP3. For mixed
selections the extraction option skips silent clips and reports the reason.
Images and media have no shared target. Files already in the selected format
are skipped.

`MediaBatchPipeline` reopens each input through the locked source reader. The
engine checks its streams again before writing. Audio and video share bounded scheduling,
folder preferences, progress, cancellation, notifications and Undo with images.
The real Explorer gestures and playback checks in the runbook remain manual.

### Stream inspection

`SandboxedMediaProbe.ProbeAsync` can read an 8 MiB memory prefix or seek through a
locked file. The latter uses a synchronous read-only handle reopened on the same
file object with an independent cursor. The child receives no source path. Each
probe runs in the zero-capability WheelConvt.MediaProbe AppContainer with 512 MiB
memory, 10 seconds of CPU and 20 seconds of wall time. Reports are limited to
64 KiB and 32 streams. A successful probe alone cannot guarantee decodability.

### Local audio engine

`SandboxedAudioConverter` checks the header, probes the locked input and selects
the first audio track. `AudioConversion.Pairs` covers 49 audio conversions between
MP3, AAC/M4A, WAV, FLAC, Ogg Vorbis, Opus and AIFF, including WMA as input only.
MP4, MOV, Matroska, WebM, AVI and ASF video with audio can target MP3.
Cover art does not count as video. Encoding discards chapters and input metadata.

A fresh WheelConvt.Audio job uses only fd input/output and allowlisted demuxers.
The parent retains rename and delete rights. It checks exit status, size and header
before committing a unique name. Cancellation kills the job and discards temporary
output. Limits are five CPU minutes, ten wall minutes and output below 2 GiB.
The size check polls during encoding, so temporary usage can exceed the limit.

Local tests generate MP4/MOV with trailing indexes past 8 MiB, extract audio,
round-trip all seven outputs, and exercise WMA, silent video, cancellation and
concurrent naming. Real long recordings, additional video containers, physical disk exhaustion and ARM64 execution remain unverified.

### Header detection

`FormatDetector.Detect` and `DetectAsync` expose a nullable `DetectionResult.Media` hint from
the first 4 KiB. Selection inspection and both batch paths use the same detector. Media returns
`Unsupported` with a null image format. The image registry still excludes media.

- WAV and AVI share RIFF with WebP. MP4, M4A and QuickTime share the existing brand parser
  with HEIC and AVIF, which retain priority. Matroska and WebM use the EBML DocType.
- Other hints include FLAC, AIFF/AIFC, Ogg, Ogg Opus, GIF and ASF (WMA/WMV). MP3 requires
  compatible MPEG Layer III headers at two consecutive frame positions. A large ID3 tag can
  leave only an ID3 hint. Free-format MP3, legacy MOV without ftyp and uncommon variants may
  remain unidentified. Headers alone cannot establish stream contents or decodability.
- `MediaHeaderTests` uses synthetic byte sequences, malformed sizes, truncated frames and a
  misleading extension. The detector never seeks beyond the inspection window, launches a
  worker or writes outputs. The EBML walk is iterative and checks remaining bytes before slicing.

Phase 2 implementation reached T11. WheelConvt has 43 enabled image conversions (Shift),
six File tools (Ctrl), presets and custom dialogs, a crop selector and an Explorer selection
shortcut. Both wheels use the sandboxed worker and support Undo. The owner confirmed the
[manual checks](PHASE2_MANUAL_CHECKS.md) on their PC. See the [T11 report](PHASE2_REPORT.md)
for package verification and remaining platform checks. Later phases need a separate request.

## What is done and committed

The repo is local only: there is no remote, so never push. The branch is `main`.

| Commit | What |
|---|---|
| f895cd8 | Phase 0 spike (throwaway, in `spike/`): drag detection, modifier tap, overlay drop target |
| a9c4c09 | Phase 0 report, decision log, Phase 1 plan (docs only) |
| 9035cab … 92234ac | Phase 1 slices S1–S10 (see the table in `docs/PHASE1_REPORT.md`) |
| f1ae9dc, 58917b4 | Manual check list and Phase 1 report |
| 5303ff6 | Fix: XMP orientation survived rotation (K2). Undo postponed and removed from the UI (K1) |
| 0cd1f18 | Real HEIC fixtures (local-only, git-ignored) and their tests; two GPS leaks fixed |
| ef58939 | Retarget .NET 8 → .NET 10 (LTS); Pkcs 8.0.2 pin; AppContainer creation mutex |
| ee207e0 | This handoff, the CLAUDE.md pointer, and the `check.ps1` timing |
| c8c0ad0 | Undo re-enabled (K1): notification + tray menu, real-path UI tests, count-only log lines |
| 1e1ec24 | K1 closed after the owner's re-test (M6) |
| 8044ebc | CLAUDE.md status: Phase 2 |
| ecdcfa7 | docs/PHASE2_PLAN.md approved; Q1–Q9 answers in the decision log |
| a34b361 | Phase 2 T1: `IImageTool`, `ToolDeclaration`, `ToolCatalog`, `ToolWheelModel`, tool parameters and validation, output naming with suffixes, natural order for Combine, the six declarations (`ImageToolDeclarations`), generated "File tools" section in CONVERSION_MATRIX.md, Phase 1 matrix snapshot test |
| df25811 | Phase 2 T2: `ImageToolBase` (shared tool path reusing the Phase 1 engine steps), `RotateFlipTool`, `ResizeTool`; tool skip outcome, "saved as another format" note, `InvalidToolSettings` error; EXIF thumbnail removed and EXIF pixel size updated; JPEG re-encoded at source quality; reduced-scale JPEG decode; multi-page total pixel cap; independent TIFF tag reader for tests |
| ecd0d37 | Phase 2 T3: `CropTool` (centred aspect or upright rectangle; already-that-shape skipped), `CompressTool` (per-format levels, target size via jpeg:extent or a 7-encode quality search, kept only if smaller); cross-tool tests (GPS in every format, thumbnail, hostile inputs, bombs) cover all four tools |
| c5a23a5 | Phase 2 T4: `LosslessStrip` (Core: JPEG/PNG metadata removal without touching pixels; rotated JPEGs keep a minimal orientation-only EXIF; trailer after end-of-image dropped), `StripMetadataTool` (lossless for JPEG/PNG after a full validating decode, ImageMagick for the rest and for rotated PNGs; always removes location); fuzz tests |
| 40b87f1 | Phase 2 T5: protocol v2 (`ToolRequest` frame with typed parameters, inputs in order with a 2 GB total, skip in results), `IToolRunner` on the pool (500-input cap before any worker starts), worker `RunToolAsync`; sandbox tests: same results as in process, skips, sync after errors, hostile × every tool, offline × every tool. Report: PHASE2_REPORT.md |
| 43d90a0 | Phase 1 fix: TIFF outputs from orientation-7 sources carried an ImageMagick page offset as XPosition/YPosition (0.56 in). `Prepare` now resets the page after auto-orienting; `PageOffsetTests` reads PNG oFFs/vpAg and TIFF positions independently for all 8 orientations |
| ba0c63a | Phase 2 T6: `CombineTool` (one image decoded at a time with every Phase 1 safeguard; image-size or A4/Letter pages turning per image, 10 mm margin, never past 300 dpi; delete-on-close temp PDF inside the sandbox; caps 512 MB embedded, 2,000 pages, 500 inputs); shared `ImageConverter.Decode`/`ToPdfPages`; R2 measured; packages rebuilt with the page-offset fix |
| 92d2d01 | Combine leaves out damaged images and reports them (owner decision): `InputFailure` in the outcome and the worker result, checked by `WorkerResult.ToOutcome` on the app side |
| 6dc46a8 | Phase 2 T7: `ToolBatchPipeline` (per-file tools in parallel with suffix names, skips discard the temp output; Combine as one job in natural order, one PDF carried by the first included input, left-out images reported, "needs two images" skip); `FileResult.ToolSkip`; `Created` = results that carry an output; end-to-end tests with real files, sandbox and Recycle Bin |
| 78d4d47 | Phase 2 T8: two wheel keys and switching (`InteractionController`), chords never a tap (`TapDetector`), `ToolWheelSession` + `ToolDefaults`, File tools wheel with preset ring (`WheelWindow`/`WheelController`), `ConversionService.StartTool`, tool notifications, Settings additions; UI tests; PHASE2_MANUAL_CHECKS.md |
| 081ae94 | Hotkey default clash (owner's H1–H3, option C): Ctrl+Alt+Space taken by another app → falls back to Ctrl+Alt+Shift+Space, saved as the setting, announced once; only the default falls back (`SelectionHotkeySetting.Candidates`, `GlobalHotkey.RegisterFirstFree`) |
| d6082de | Phase 2 T10: selection hotkey (default Ctrl+Alt+Space, on). Native: `GlobalHotkey` (RegisterHotKey with MOD_NOREPEAT on its own message-loop thread; "taken" reported; freed on dispose and by Windows on exit), `ExplorerSelectionReader` (ShellWindows → the window in front, Windows 11 active tab via its ShellTabWindowClass window, Desktop via FindWindowSW/SWC_DESKTOP → SelectedItems → file-system paths; STA thread, 1 s limit, at most 1,000 items). Core: `Hotkey` (rules of decision B), `SelectionHotkeySetting`, `HotkeyPlan` (selection → open the wheel or a notification message, decision C), `InteractionController` keyboard mode. App: the hotkey wheel takes focus (Q7) and is driven by mouse or keys, closes on a choice, Esc, focus lost or not being in front, gives Explorer the focus back after a choice or Esc; Settings shortcut box with "taken" check; Help text names the shortcut. Tests: Core, Native (register/taken/dispose/killed process/press), opt-in real Explorer test (`WHEELCONVT_EXPLORER_TESTS=1`), FlaUI (keys, switching, focus return, focus lost, folders, Settings) |
| f4c44bd | Phase 2 T9: "Custom…" as the last choice of a tool's ring (Compress, Resize, Combine; Crop for one file), opening a dialog after the wheel has closed (never inside the OLE drop). Resize dialog (percent, longest side, width × height: Fit = keep aspect ratio, shrinks only, decision A; or exact), Compress dialog (level or target size; target greyed out with a note when a file is saved as PNG/TIFF, decision D), Combine dialog (page size, reorder; `KeepGivenOrder` in the pipeline), crop selector (preview from the worker as raw BGRA via new protocol frames `PreviewRequest`/`PreviewResult`, capped at 4 MB and checked exactly; drag, move, corner handles, shape lock, X/Y/W/H boxes where the typed value wins, arrows/Shift+arrows; rectangle in upright source pixels). Core: `ResizeMode.Fit`, `CropSelection`, `CustomInput`, `RecentToolValues` (%LOCALAPPDATA%, numbers only, decision B), `ImagePreview`; `CropOutsideImage` error for a page smaller than the rectangle (decision C). Tests: Core, engine (preview upright for 8 orientations × 3 formats, hostile, Fit, multi-page crop), sandbox (preview, hostile, offline, end-to-end custom values), FlaUI (every dialog, crop selector, Custom by keyboard and pointer), architecture (no decoder in the app, by metadata and at run time) |
| 7822275 | Fix (owner's manual test, K7): only the choice in line with a tool could be reached by mouse. Design A (owner-approved): choices fan out centred on their tool (`ToolWheelLayout`, Core); the outer half of the tool band, the gap and the band keep the tool, switching only in the inner half; a faint backing disc so gaps no longer fire "drag left"; the highlight only follows a pointer that really moved. Tests: Core pointer paths, real-window pointer traces at the centre and every edge/corner (`ToolsWheelPointerUiTests`), every choice's output name and size through the sandbox (`ToolChoiceOutputTests`) |
| T11 | Published worker self-test for Resize, native library check by architecture, package verification and Phase 2 report |

What exists:

- **Core** (`src/Core`, `net10.0`):
  - magic-byte detection;
  - the capability matrix (50 pairs, 43 enabled; see `docs/CONVERSION_MATRIX.md`, which is generated);
  - the wheel model and placement;
  - naming and collisions;
  - the batch pipeline, cancel, the allowance gate stub, and Undo logic.
- **Engines.Images** (`net10.0`): Magick.NET 14.17.2 with a deny-by-default `policy.xml`, plus
  PDFsharp 6.2.4 for PDF output. It also covers:
  - the SVG sanitiser;
  - auto-orient and resetting EXIF/XMP orientation;
  - sRGB conversion;
  - GPS removal.
- **Worker** (`src/Worker`): decodes and encodes in a separate process. It runs in an
  **AppContainer with zero capabilities** (no network, no user files, no child processes) inside a
  job object:
  - 2 GB memory cap;
  - a CPU budget for each conversion;
  - a wall clock of 120 s + 1 s/MB, capped at 10 min.

  The framed pipe protocol treats everything coming back from the worker as untrusted.
- **Native** (`net10.0-windows`). All Win32 code lives here:
  - low-level mouse and keyboard hooks on their own thread;
  - the OLE drop target (reads the drag data once, returns Copy only);
  - safe output files (a delete-pending temp file, then an atomic rename that never replaces);
  - the sandbox launcher, monitors and DPI, and the Recycle Bin for Undo.
- **App** (WPF): tray icon, wheel, notifications, settings, "How to use", `--self-test`,
  single instance, and Start with Windows.
- **Packages:** `scripts/publish.ps1` builds self-contained win-x64 and win-arm64 folders into
  `artifacts/publish/<rid>`, with license notices included.
- **CI:** `.github/workflows/ci.yml` has a Windows job and an Ubuntu job. **It has never run**,
  because there is no remote.

## Known issues and what is untested

| # | Issue | Status |
|---|---|---|
| K1 | **Undo**: no Undo button appeared during the owner's manual test | **Closed 2026-10-21.** Re-enabled 2026-10-21 (c8c0ad0) and passed the owner's manual re-test (M6, all four checks) on Windows 11 x64. The failure was not reproduced on the real conversion path (new UI tests `UndoUiTests`). Likely cause: the notification auto-closes after 12 s. Now also in the tray menu ("Undo last conversion", greyed out when there is nothing to undo). The log says "undo offered" / "undo from notification|tray" with counts only |
| K2 | Sideways photo stayed sideways | **Fixed** (XMP orientation) and confirmed by the owner |
| U1 | **ARM64 package never run.** It was only checked to be a real ARM64 build | Manual check I4 |
| U2 | **Windows 10 never run**; no clean VM of any kind tested (x64 or ARM64, standard user, no admin) | Manual checks I1–I3, I5, I6 |
| U3 | **Alt key** as the wheel key is untested, so it isn't offered (Shift is the default, Ctrl is optional) | Spike check list `docs/PHASE1_PENDING_MANUAL_CHECKS.md` |
| U4 | Drags from **email clients** (virtual files: out of scope, must show "Save the file first") and from a **browser's downloads list** | Pending manual checks (P-list, M14) |
| U5 | Multi-monitor, mixed DPI, screen edges and corners, high contrast and Narrator | Phase 2 section D passed on the owner's PC. Other hardware remains unverified. |
| U6 | **Elevated windows** (documented limitation: no wheel; nothing must get stuck) | Manual check E1 |
| U7 | Batch, cancel, settings and tray checks (M10–M17, S1–S9) and the real-world files R3–R9 (CMYK, transparency, multi-page TIFF, huge panorama, SVG, broken download) | Run by the owner, but no results were reported item by item. Treat them as **unconfirmed** unless the owner says otherwise |
| U8 | CI never run; FlaUI tests on a GitHub runner need an interactive desktop | Needs a remote; ask the owner |
| K4 | **UI test harness timing under load** (2026-10-22): the first UI test's test host took over 15 s to start, and UI Automation calls timed out (COMException 0x80131505), while the other test projects used every core on battery. The 100 MP test also failed once (time budget) | **Harness fixed** in the T1 commit: host start-up wait 60 s, and UI Automation timeouts count as "not found yet" while waiting. What the tests check is unchanged. Note: piping `check.ps1` through PowerShell 5.1 with `*>&1` aborts at the first stderr line and hides failure messages; run it as `powershell -File scripts/check.ps1 > log 2>&1` |
| K5 | **TIFF outputs carry no EXIF at all** (found 2026-10-23): ImageMagick writes no EXIF or GPS directory into TIFF, so "keep metadata" (the default) silently drops EXIF in every TIFF output, conversions included. Location can't leak there. The Phase 1 GPS test was only checking fields libvips can see, which never include TIFF GPS; it now also reads the TIFF tags | **Accepted by the owner 2026-10-24** (decision log): documented, privacy-safe, not worked around |
| K6 | **Smart App Control blocks unsigned builds** (2026-10-23): it refused to load a freshly built, unsigned test DLL on the owner's PC (Code Integrity event 3077). The owner turned it off on this PC. Customers with Smart App Control on would very likely have our unsigned app blocked the same way | Code signing (Phase 7) is likely required, not optional. If tests are ever blocked again: Code Integrity log, event 3077 |
| K7 | **File tools wheel: only the choice in line with a tool was reachable** (owner, 2026-10-25, Crop). The choices ring used the tools' angles all round the circle, the tool band switched tools on the way out, and transparent gaps in the layered window made OLE report "drag left", clearing the highlight | **Fixed 2026-10-25** (design A, see the commit table). Conversions wheel was not affected by the ring problem but gets the backing disc and the moved-pointer rule too. **Closed 2026-10-31:** the owner's re-tests W2/W3, W12–W15 and D1/D2 passed |
| K3 | The **performance test is flaky on battery**: it failed in 2 of 4 full `check.ps1` runs on 2026-10-20 and passes on its own | Not fixed; see "check.ps1 timing". Ask the owner before touching it |
| U9 | HEIC: no independent HEVC pixel decoder on this PC, so "content upright, natural colour" is a by-eye check | Owner passed section H on their PC |

The full check list with expected results is in `docs/PHASE1_MANUAL_CHECKS.md`. The spike leftovers
P1–P13 are in `docs/PHASE1_PENDING_MANUAL_CHECKS.md`.

**Open risks** (details in `docs/PHASE1_REPORT.md`, "Open risks"):

- HEVC patent exposure from shipping libde265.
- Old librsvg 2.40.20 (mitigated by the sanitiser and the sandbox).
- LGPL source-offer obligations before sale.
- Unsigned exe with global hooks may trip SmartScreen or antivirus.
- Running from a USB stick or network share.
- The uninstaller must remove the Run key and the AppContainer profile (Phase 7).
- `docs/perf-baseline.json` (2,674 ms) was recorded on .NET 8. The .NET 10 runs pass within the
  2× tolerance; re-record only on the owner's PC and only if asked.

## Decisions made, and why

The authoritative list is the decision log in CLAUDE.md. Do not contradict it without asking. The
reasons:

| Decision | Why |
|---|---|
| C# / WPF, now **.NET 10 LTS** (retargeted 2026-10-19) | .NET 8 support ends November 2026. The retarget was an isolated change with no behaviour changes |
| Offline only; no network in conversion code; the worker has 0 AppContainer capabilities | Privacy promise. Hostile files can't phone home even if a decoder is exploited. Proven by a test with a local listener |
| Decode only in a sandboxed worker, never in the app | A decoder crash or exploit can't take down or abuse the app, which holds global hooks |
| **Shift** is the default wheel key; Ctrl is an option; Alt is excluded | Shift tested cleanly in Phase 0. Alt is untested |
| Real files on disk only; never fetch a URL; virtual files out of scope | Keeps the offline guarantee. Virtual files need their own spike |
| Read drag data once on DragEnter and cache it (including a failure) | Avoids retry loops and per-mouse-move work while Explorer's drag is live |
| HEIC **input** via Magick.NET (libheif + libde265), option D-a; **no HEIC output** | iPhone photos are the main use case. HEVC encoding has licensing and patent issues. Patent risk is open |
| Mixed selections: show a target only if every convertible file supports it; skip files already in that format | Predictable wheel; no partial surprises |
| Folders: "Folders aren't supported yet" | SPEC 10.4 is still open |
| GPS removed by default; other metadata kept | Privacy without destroying useful metadata. This found and fixed two real GPS leaks |
| Phase 1 settings defaults: PHASE1_PLAN.md section 8 | Approved by the owner |
| Test-only dependencies: FlaUI, PdfPig, NetVips (+ Native) | Independent decoders prove our outputs. The license check fails if a shipped project references them |
| `System.Security.Cryptography.Pkcs` pinned to 8.0.2 | The .NET 10 SDK audit flagged 8.0.1 (via PDFsharp) for two DoS advisories. Approved by the owner |
| HEIC fixtures stay **local-only** in `fixtures-local/heic/` (git-ignored) | Their license is unknown. **Never commit or redistribute them.** Their tests run only when the files are present (`docs/LOCAL_FIXTURES.md`) |
| Undo postponed (2026-10-18), then re-enabled with a tray item (2026-10-21) | It failed the manual test; the app must not promise what doesn't work. Re-enabled once a real-path UI test proved it, with a tray item so Undo doesn't vanish with the 12 s notification |
| Approved deviations from the plan | Wall clock scales with size; ImageMagick heap 512 MB with the rest spilled to mapped files; UI tests feed keys after the hook (never real keystrokes) |

## Build and run

All commands run from the repo root in PowerShell, on Windows (the SDK is pinned by `global.json`
to 10.0.400 with latestFeature roll-forward; 10.0.402 is installed).

| What | Command |
|---|---|
| Full check, required before every commit | `./scripts/check.ps1` |
| Build | `dotnet build WheelConvt.sln -c Release` |
| Tests (any one project) | `dotnet test tests/Core.Tests` (also Engines.Images.Tests, Native.Tests, Integration.Tests, App.UITests) |
| Format check | `dotnet format WheelConvt.sln --verify-no-changes` |
| Run the app from source | `dotnet run --project src/App -c Release` |
| Self-contained packages | `./scripts/publish.ps1` (or `-Rid win-x64` / `-Rid win-arm64`) |
| Check an installed copy | `WheelConvt.exe --self-test` (exit code 0 = pass) |
| Regenerate the matrix doc | `dotnet test tests/Engines.Images.Tests --filter MatrixDoc -e UPDATE_MATRIX_DOC=1` |

`check.ps1` runs these steps in order:

1. Restore and build into `artifacts/check` (so a running copy of the app can't lock files).
2. Format check.
3. All tests except the `Performance` and `LocalFixtures` categories.
4. The local HEIC tests. They run only if `fixtures-local/heic/*.heic` exists; otherwise the step
   prints SKIPPED.
5. The performance test, run alone.
6. The license check.

A normal run takes **about 8–9 minutes** on battery and about 5 on mains power (see the timing below). The UI tests open small
windows for about a minute and a half. Don't use the mouse over them.

More detail is in `docs/RUNBOOK.md`: where settings, logs and the sandbox profile live, and how to
debug the worker.

**Gotchas on this PC:**

- The C: drive runs low on space. A full disk makes the 100 MP test fail as "out of memory". If
  that happens, clear `artifacts/` and the `bin`/`obj` folders.
- PowerShell `-match` is case-insensitive, so "FAILED" matches "Failed: 0". Use `-cmatch` when
  scanning logs.

## check.ps1 timing (2026-10-20, .NET 10)

Measured on the owner's laptop **on battery**, 12 logical CPUs, incremental build. A full run takes
**8.2–8.7 minutes**. On 2026-10-19, probably on mains power, it took about 5 minutes.

| Step | Time on battery (2026-10-20) | 2026-10-19 run |
|---|---|---|
| Restore, build, format | ~1 min | ~1 min |
| Main tests: Spike 45, Core 188, Native 35, Engines 362, UI 13, Integration 17 (projects run in parallel) | ~2 m 40 s; Integration is the longest at ~2 m 38 s, then UI ~1 min | ~2 m 10 s |
| Local HEIC tests (22, only when the files are present) | **3 m 17 s – 3 m 57 s** | 1 m 28 s |
| HEIC through the sandboxed worker (1) | 18–27 s | 7 s |
| Performance (1, run alone) | ~20 s | 6 s |
| License check | seconds | seconds |

This is under the 12-minute threshold, so nothing has been split out. The HEIC step is the slowest,
and it only runs on a PC that has the local files.

**Flaky performance test (found 2026-10-20, not fixed):**

- `Twelve_megapixel_jpeg_to_webp_stays_within_the_baseline` failed in 2 of 4 full runs on battery
  and passed in every run on its own (5 of 5), including straight after the HEIC step.
- Its limit is 2 × the baseline (2,674 ms, recorded on .NET 8), which is 5,348 ms.
- Measured on 2026-10-22 (full run on battery, with `check.ps1` started as a child process so the
  message isn't lost): **5,521 ms** against the 5,348 ms limit, about 3% over. On its own it passes.
- Likely cause: battery power throttling after about 8 minutes of sustained load.
- Before changing the test, tolerance or baseline, ask the owner. Options are to always print the
  median, run on mains power, or re-record the baseline on .NET 10.

## Next steps

- Complete physical touch, Alt in Explorer, cross-volume, Share picker and Terminal checks in [Phase 6](PHASE6_REPORT.md).

- Check real PDFs and decks in desktop applications using [the Phase 5 checklist](PHASE5_REPORT.md).
- Verify Phase 4 with real files and Windows Explorer using [the checklist](PHASE4_REPORT.md).
- Platform validation (T-M13) remains open on clean Windows 10 and 11 installations, including
  ARM64. Use the [runbook](RUNBOOK.md) and the [manual checklist](PHASE2_MANUAL_CHECKS.md).
- Keep the unresolved Phase 1 verification items above and the owner code review on the release checklist.
- Validate real phone recordings, playback sync and high-resolution performance using the runbook. Get approval for the next slice, packaging or new formats.
- Before release, resolve the HEVC
  decision, LGPL source offer, signing, installer, uninstaller and remote CI.

## Rules that are easy to forget

- Work in one slice per session and don't start the next slice unprompted.
- `./scripts/check.ps1` must pass before every commit.
- Commit locally only; never push.
- Ask before adding a dependency (state its license), changing a default, changing the capability
  matrix, or deviating from SPEC.md.
- Never weaken, skip or delete a test to make it pass.
- Never log file names or paths by default.
- Never commit anything in `fixtures-local/`.
- You cannot see the screen. For anything interactive, give the owner a check list and wait for
  their results.
