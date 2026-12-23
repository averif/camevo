# CLAUDE.md — rules for working in this repo

Read SPEC.md first, every session. SPEC.md says what we build; this file says how you must work.
Then read **docs/HANDOFF.md**, every session: what is done, known issues, decisions, commands and next steps. Keep it current when you finish a task.

## Current status
- The owner selected Camevo as the product name. Keep WheelConvt in existing technical identifiers and paths for compatibility.
- **Phase 7 implemented locally.** See [Store readiness](docs/PHASE7_REPORT.md) for the remaining release gates. See [Windows file actions](docs/PHASE6_REPORT.md) for the third wheel, folder and touch behavior and the remaining manual checks. Standard builds include images, data, PDF, slides and file actions. Only the private local x64 preview bundles verified media tools. No live checkout, public distribution or submission is authorized.

## Stack
C# on .NET 10 (LTS). WPF for UI. Core and Engines target `net10.0` (cross-platform); Native and App target `net10.0-windows`. Tests: xUnit; FlaUI for UI tests; golden-file/fixture tests for conversions. CI: GitHub Actions (`windows-latest` for the full build, plus a cross-platform job for Core/Engines).

## Environment honesty
- WPF and Win32 code can only be built and run on **Windows**. If you are not on Windows, say so, work only on Core/Engines/tests, and clearly mark any Native/App code as **unbuilt and untested**. Never claim UI or hook behavior works unless it was actually run.
- You cannot see the screen or feel drag behavior. For anything interactive, give me a manual test checklist and wait for my results.

## Commands (create these early and keep them working)
- `dotnet build`, `dotnet test`
- `dotnet format --verify-no-changes`
- `dotnet publish -c Release -r win-x64 --self-contained` (and `win-arm64`)
- `./scripts/check.ps1` runs build, format check, tests, and the license check; it must pass before any commit.

## Non-negotiable rules
1. **Preserve originals in conversions and tools.** The only relocation is the explicit Phase 6 Move action after folder selection and confirmation. Read-only on inputs. Write outputs to a temp file, then rename. Never overwrite; number collisions. Undo moves outputs to the Recycle Bin.
2. **Inputs are hostile.** Detect formats by magic bytes. Decode in the worker process with time and memory limits. Validate dimensions before allocating. Disable dangerous ImageMagick coders via `policy.xml` if ImageMagick is used. SVG rasterization must not load external resources.
3. **Stay offline.** No network calls in conversion code, ever. The only permitted network use is the update check (user-disableable) and, in a later phase, license validation. Add and maintain the test that proves conversions make no network connections.
4. **Privacy in logs and crash reports.** Never log file names, paths, or contents by default. Crash reporting is opt-in. Never send anything derived from user files anywhere.
5. **Native code discipline.** All Win32 / P/Invoke code lives in `Native` behind interfaces. Hook callbacks must return in well under a millisecond or two: copy minimal data, hand off to a queue, and return. Never block, allocate heavily, or call into UI from a hook callback. Always unhook on exit and on unhandled exceptions. Never leave an invisible overlay capturing input. Per-monitor DPI v2 awareness. Overlay windows are non-activating and must not steal focus.
6. **Licensing.** Do not add any dependency without asking me first and stating its license. **No AGPL or GPL code linked into the app** (no iText, no Ghostscript, no x264/x265 in-process). GPL tools may only be considered as separate executables after I approve. Maintain `docs/THIRD_PARTY_LICENSES.md`; the check script fails if a bundled library is missing from it.
7. **No invented APIs.** Before writing code against Magick.NET, NetVips, libheif, PDFsharp, FlaUI, or any Win32 API, check the current docs and the installed package's real types. If you are not sure a function, flag, or behavior exists, say so instead of guessing.
8. **Tests are the definition of done.** A feature is done only when its tests pass and the Phase 1 acceptance criteria that apply (SPEC.md section 5.4) are green. Never weaken, skip, or delete a test to make it pass; fix the code or explain why the test is wrong.
9. **Originality.** Do not copy Tangerine's name, artwork, icons, copy, or screenshots. Our visuals and text are our own.
10. **Ask before** changing the capability matrix, adding a dependency, changing a setting's default, or deviating from SPEC.md.

## Code standards
- `Nullable` enabled, warnings as errors, analyzers on. No `async void` except event handlers. Always pass `CancellationToken`.
- Core logic (capability matrix, naming/collision rules, job pipeline, allowance gate) is pure and unit-testable with no UI or Win32.
- Every converter implements `IConverter` and declares its supported input→output pairs; the wheel is generated from that data. Never hard-code wheel items.
- Errors are typed and mapped to short friendly messages; no silent `catch`.
- User-facing text goes through resource files (ready for localization).
- Accessibility is part of "done": keyboard operation, screen-reader names, high contrast, reduced motion.

## Workflow for every task
1. Restate the task and list the SPEC.md sections and acceptance criteria it touches.
2. For anything non-trivial, give a short plan and wait for my OK.
3. Write tests first or alongside. Implement in small steps.
4. Run `./scripts/check.ps1`. Fix failures.
5. **Hostile review pass:** re-read your diff as an attacker and as a careless user. List ways a malicious file could crash or exploit the app, ways a conversion could damage or overwrite a user file, and ways a hook or overlay could get stuck. Fix or report each.
6. Summarize: what changed, tests added, what is unverified, and what I must test manually on Windows. Then commit.

Keep each session to one slice. Do not start the next slice unprompted.

## Phase 0 reporting
The spike is throwaway. When done, give me a written result against every pass criterion in SPEC.md section 4, including: which modifier keys worked best, how Explorer's own drag cursor behaved, any focus or stuck-hook issues, and a recommendation (continue, or use the fallback design).

## Manual checks I must run (remind me)
- Drag from Explorer, Desktop, a browser downloads list, and an email client.
- Single and multi-monitor; mixed DPI.
- Clean Windows 10 and 11 VMs, x64 and ARM64, no admin.
- Elevated-window behavior (documented limitation).
- Real-world files: iPhone HEIC, huge panoramas, transparent PNGs, CMYK JPEGs, animated GIFs, multi-page TIFFs, broken downloads.
- Read hook, overlay, and worker-process code line by line.

## Decision log (append when we decide; do not contradict without asking)
- Language and UI: C# / .NET 8 / WPF.
- Offline-only; no uploads; opt-in crash reporting.
- Phase order: spike → image converter → image tools → audio/video → archives/docs/sheets/subtitles → PDF/slides → file actions → licensing and release.
- HEIC output: not shipped in Phase 1 unless a licensing decision says otherwise.
- Payments if selling direct: Dodo Payments (owner is India-based).
- Phase 0 result (docs/PHASE0_REPORT.md): wheel opens in ~5 ms, focus never stolen, correct paths on Win 11 x64. Several items still untested.
- Default wheel key is Shift (provisional). Ctrl is a Settings option. Alt is excluded unless it tests clean.
- Phase 1 converts only real files on disk (non-empty file-drop list). Web-page drags and anything without a real path show "Save the file first, then drag it" and offer no conversions.
- Never fetch a URL from a drag. The offline guarantee stays intact.
- Virtual files (email attachments and similar) are out of scope for Phase 1; they need their own spike later.
- Read drag data once on DragEnter, cache the result (including a failure), log it once. No retry loops, no per-mouse-move reads.
- Phase 1 plan approved (docs/PHASE1_PLAN.md). Build slice by slice; stop after S5 and S10 for a full report.
- HEIC input: decode via Magick.NET (libheif + libde265), option D-a. **Open risk:** HEVC patent exposure from shipping libde265; revisit before paid release.
- Mixed selections: a target shows if every convertible file supports it; files already in that format are skipped.
- Folders dropped on the wheel in Phase 1: skipped with "Folders aren't supported yet" (SPEC 10.4 still open).
- Location (GPS) metadata is removed by default; the rest of the metadata is kept by default.
- Phase 1 settings defaults in PHASE1_PLAN.md section 8 are approved.
- Test-only dependencies approved: FlaUI, PdfPig, NetVips + NetVips.Native. Test projects only; the license check fails if a shipped project references them.
- HEIC test fixtures come from the owner later; HEIC tests are added when they arrive.
- Manual test (owner, Phase 1): **Undo is postponed.** It failed (no Undo button appeared) and is removed from the notification, tray menu and help until it works. Known issue in docs/PHASE1_REPORT.md. The tested Core Undo + Native RecycleBin stay in the code, unused.
- Manual test (owner, Phase 1): a sideways photo stayed sideways. Fixed: XMP tiff:Orientation is now reset to 1 with EXIF after pixels are made upright (ImageMagick only updated EXIF). All 8 orientations x JPEG/TIFF/WebP sources x all outputs are covered by tests.
- Retargeted from .NET 8 to .NET 10 (LTS) on 2026-10-19 at the owner's request (.NET 8 support ends Nov 2026). Isolated change: no behaviour or dependency-version changes.
- Undo re-enabled on 2026-10-21 (K1), owner-approved, with a tray-menu "Undo last conversion" item that stays available after the notification closes (greyed out when nothing to undo or a batch is running). The old Undo code worked when a new UI test ran a real batch, so the manual failure was not reproduced. The likely cause is the notification closing itself after 12 s. Log lines "undo offered" and "undo from <source>" (counts only) now show what happened. Owner to re-test M6.
- Manual test (owner, 2026-10-21): Undo (M6) passed all four checks on Windows 11 x64. **Known issue K1 is closed.**
- Phase 2 plan approved 2026-10-22 (docs/PHASE2_PLAN.md), with the recommended answers: Q1 preset ring + Custom dialogs (visual crop selector, single file); Q2 tools on HEIC/BMP/SVG write JPG/PNG/PNG with a note; Q3 multi-page TIFF all pages, animations first frame; Q4 Tools key defaults to Shift if Conversions is Ctrl, keys never equal; Q5 JPEG Crop/Rotate re-encode at source quality, no new library; Q6 selection hotkey Ctrl+Alt+Space; Q7 the hotkey wheel takes focus like a context menu (rule 5 exception for that mode only); Q8 output suffixes as in plan section 4; Q9 Compress writes nothing when the result is not smaller. No new dependencies. Stop after T5 and T11 for a full report.
- K5 accepted 2026-10-24: TIFF outputs carry no EXIF (ImageMagick writes none), so "keep metadata" does not apply to TIFF; this is privacy-safe and documented, not worked around.
- Combine with a damaged image (owner, 2026-10-24): the damaged, cut-off, unsupported or too-large image is left out and reported; the rest are combined. The whole job fails only for job-level problems (its own limits, cancel, out of memory, write failure) or if no image is usable.
- T9 plan approved 2026-10-31 (owner), recommended answers: A Resize Custom "keep aspect ratio" = new Fit mode (fit inside W×H, either side may be blank; shrinks only, like long edge); B last custom values remembered in %LOCALAPPDATA%\WheelConvt\recent-tools.json, numbers only; C crop on multi-page TIFF: selector shows page 1, the rectangle applies to every page, a file with a smaller page fails with a clear message; D Compress target size greyed out with a note when any selected file is saved as PNG/TIFF; E crop selector centred on the drop monitor, at most 80% of it, takes focus like the dialogs. Preview comes from the sandboxed worker as raw pixels (≤1024 px); the app has no image decoder.
- Manual test (owner, reported 2026-10-31): the wheel fix re-tests W12–W15, W2/W3, D1/D2 passed. **Known issue K7 is closed.**
- T10 plan approved 2026-11-02 (owner), recommended answers: A the Explorer selection reader gets an opt-in test (WHEELCONVT_EXPLORER_TESTS=1, off in check.ps1) that opens a real Explorer window; tabs, Desktop and virtual folders stay manual (T-M7, T-M8); B the hotkey needs Ctrl and/or Alt (Shift optional, no Win) plus a letter, digit, F1–F24, Space or navigation key; Alt+Space, Alt+F4, Ctrl+Alt+Delete and similar are refused; C "Select files in File Explorer first" and the other no-selection messages use the existing notification window.
- Hotkey default clash (owner, 2026-11-04, option C): Ctrl+Alt+Space was taken by another app on the owner's PC (H1–H3). The default stays Ctrl+Alt+Space, but when it is taken WheelConvt falls back to Ctrl+Alt+Shift+Space, saves that as the setting, and says so once in the notification. Only the default falls back; any other shortcut the user chose is never swapped.
- Phase 2 T11 (2026-12-13): owner confirmed W/K/C/H/D on their PC including the shortcut fallback. Full check and published x64 self-test passed (JPEG, PDF and Resize). ARM64 built and architecture checked. Clean-machine testing and ARM64 execution remain open (T-M13). See docs/PHASE2_REPORT.md.
- Phase 3 (2026-12-13): owner approved FFmpeg-Builds Windows x64 LGPL ffprobe for local probing and tests only. The pinned binary reports LGPL-3.0-or-later. The capability matrix stays image-only.
- Phase 3 (2026-12-14) The owner approved the matching LGPL-3.0-or-later ffmpeg.exe for local audio conversion and tests. Outputs are MP3, M4A, WAV, FLAC, Ogg Vorbis, Opus and AIFF. WMA is input-only. Video extraction targets MP3. Packaging and wheel activation remain separate.
- Phase 3 (2026-12-15) The owner approved the local audio wheel for drag and the selection hotkey with background probing, batches and cancellation. Enable only with WHEELCONVT_AUDIO_DIR and verified x64 executables. Release packaging remains unchanged.
- Phase 3 (2026-12-15) The owner approved the local video engine with the pinned LGPL build. MP4, MOV and MKV use H.264/AAC, WebM uses VP9/Opus and GIF is silent. AVI and WMV are input-only. No video wheel or packaging changes.
- Phase 3 (2026-12-15) The owner requested video targets on the existing opt-in conversion wheel. MP3 extraction skips silent clips and reports the reason. No media binaries ship.
- Phase 3 (2026-12-15) The owner delegated choices for the next video tools slice. The opt-in Tools wheel offers six preset-based edits. Edited copies use MP4, single frames use PNG, compression skips results that are not smaller and Mute skips silent clips. Ordered multi-video Merge is separate.
- Phase 3 (2026-12-15) The owner approved local Merge Videos with an order dialog, padded aspect ratios, silence for missing tracks and one MP4. Limit to 2–16 clips per job to bound simultaneous decoders. The first ordered clip sets the output name and canvas. No packaging changes.
- Phase 3 (2026-12-15) The owner approved Trim, Compress, Merge and Normalize on the opt-in audio Tools wheel. Use FLAC for edits and MP3 for compression. Merge 2–16 ordered tracks as 48 kHz stereo. Keep release packaging unchanged.
- Phase 3 (2026-12-15) The owner approved local media validation and fixes for rotated phone video, mixed codecs, long recordings and the 16-input boundary. Use the displayed orientation of the first clip for Merge. No packaging or dependency changes.
- Phase 3 (2026-12-15) The owner approved a local Windows x64 preview with the pinned LGPL-3.0-or-later tools, notices, automatic verification and packaged conversion tests. Keep it outside artifacts/publish. Standard packages stay image-only by default. No distribution or push.
- Phase 3 (2026-12-22) The owner approved synthetic 4K and sync checks. Preserve relative audio and video start times during Merge. Real phone and HDR validation remains open.
- 2026-12-22 The owner delegated implementation choices through Phase 4. Added media disk budgets, sandboxed data conversions and three tools. Worker libraries are SharpCompress, ExcelDataReader, RtfPipe, HtmlAgilityPack (MIT) and Markdig (BSD-2-Clause). Use values and text for portability. Under SPEC §2.2, keep legacy XML Pages and zipped RTFD as best-effort inputs only. Drop Pages output, modern IWA parsing and directory bundles because reliable fidelity is unavailable. Do not create disguised DOCX files.
- 2026-12-23 The owner approved shipping PdfPig, updating the matrix and choosing the remaining Phase 5 implementation. Use PDFsharp in the worker for editing and owner-authorized password operations, PdfPig for embedded text, PDFium for page images and OpenMcdf for legacy PPT. Keep the Phase 4 decision to omit Pages output under SPEC §2.2. PPT is a text projection. PPTX rendering approximates common text and image content. Keep the Open XML validator test-only.
- 2026-12-23 The owner requested Phase 7 through completion and delegated choices. Microsoft Store only for commerce. Default to 30 successful jobs per UTC month and a durable Pro unlock with a proposed US price of $9.99. Keep previews unrestricted and media out of Store packages. Local test signing only. See docs/PHASE7_REPORT.md.
- 2026-12-23 The owner requested Phase 6 through completion and delegated choices. The third key defaults to Alt under SPEC §2.1. Support all six key assignments and test holds and chords. Windows desktop Share uses the Windows SDK target 10.0.17763.0. Shell actions do not consume allowance. The shelf is session-only, folder conversions remain out of scope and Move requires explicit confirmation. Real Alt behavior and touch hardware remain manual checks.
