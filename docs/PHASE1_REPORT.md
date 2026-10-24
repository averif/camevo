# Phase 1 report: image converter (after slice 10)

**Status:** all 10 slices built and committed. `./scripts/check.ps1` passes: 409 automated tests
plus the isolated performance test, format check, and license check. **Waiting for the owner's
manual test pass** ([PHASE1_MANUAL_CHECKS.md](PHASE1_MANUAL_CHECKS.md)). Built and run on Windows 11
x64 (build 26300). Nothing ran on Windows 10 or ARM64.

## Slices

| Slice | Commit | Delivered |
|---|---|---|
| S1 | 9035cab | Magic-byte format detection (Core) |
| S2 | 8ee2b0b | Capability matrix (50 pairs, 43 enabled), wheel model, placement, generated `CONVERSION_MATRIX.md` |
| S3 | 75140db | Crash-proof outputs (delete-pending temp + atomic rename), numbering, original guard |
| S4 | c7c6eaa | ImageMagick + PDFsharp engine, locked-down policy, GPL gate |
| S5 | f2ca743 | Hostile inputs, friendly messages, malicious-SVG proof |
| S6 | b710074 | Worker process in an AppContainer (no capabilities) + job object |
| S7 | ed3cf91 | Batch pipeline, cancel, Undo (Recycle Bin), allowance gate stub, perf baseline, 100 MP |
| S8 | 7c22108 | Production hooks, OLE drop target (read once, Copy only), monitor helpers |
| S9 | f98c501 | WPF app: tray, wheel, notifications, settings; FlaUI tests |
| S10 | 92234ac | Self-contained x64/ARM64 packages, `--self-test`, runbook |

## SPEC 5.4 acceptance criteria

| AC | Status | Evidence / what's missing |
|---|---|---|
| 1 Format matrix | **Partial** | 37 of 43 enabled pairs pass: each output decoded by NetVips or PdfPig, with size, colours, alpha kept or flattened, EXIF orientation, P3 → sRGB, CMYK checked. **The 6 HEIC-input pairs wait for your iPhone files.** |
| 2 Never destructive | **Pass** | Original bytes and timestamps unchanged (unit and end-to-end); numbered collisions; process killed or crashing mid-write leaves nothing; cancel leaves no temp files |
| 3 Hostile inputs | **Pass** (automated) | Zero-byte, truncated, garbage, wrong format, polyglots, bombs (PNG, JPEG, TIFF, BMP, WebP, 600-page TIFF) and malicious SVGs fail with typed friendly errors within time limits, in-process and through the sandboxed worker. A 200,000-deep SVG and an exponential `<use>` SVG can't take the app down. Not covered: crafted AVIF/HEIC bombs |
| 4 Offline | **Pass** | The worker runs in an AppContainer with 0 capabilities (proven: network, user files and child processes denied). Every enabled non-HEIC pair plus a hostile SVG convert while a local listener sees **zero** connections and a canary file never appears |
| 5 Batch | **Pass** | 1 bad file in 10 → 9 converted, summary exact; cancel < 3 s with no temp files; bounded parallelism |
| 6 Wheel | **Automated parts pass; rest manual** | UI Automation tests: items match the matrix; arrows, Enter and Esc; Esc creates nothing; messages for empty / folder / unsupported drags; screen-reader names; never takes focus. **Manual:** opens within 150 ms on a real drag (Phase 0: ~5 ms), dropping on an item converts the right files |
| 7 Performance | **Pass** (this PC) | 12 MP JPG→WebP: baseline 2,674 ms in `docs/perf-baseline.json`; fails above 2× (CI 4×). 100 MP converts within the 2 GB worker cap. Decoding never runs in the app process |
| 8 Install | **Partial** | The self-contained x64 folder runs and passes `--self-test` here. **Manual:** clean Windows 10 and 11 VMs, x64 and ARM64, no admin |
| 9 Interaction matrix | **Manual** | Explorer, Desktop, browser downloads, email; monitors; DPI. The elevated-window limitation is in the app's "How to use" and the runbook |
| 10 Licenses | **Pass** | `THIRD_PARTY_LICENSES.md` complete; the check fails on unlisted or test-only packages in shipped projects; no GPL/AGPL linked (FFTW, JBIG-KIT, x265, kvazaar checked absent); notices ship in each package |

## Deviations from the approved plan (please confirm)

1. **Wall-clock timeout** is 120 s **+ 1 s per MB of input, max 10 min** (plan: flat 120 s). Otherwise
   a 100 MP photo on a slow PC times out.
2. **ImageMagick keeps at most 512 MB of pixels on the heap.** The rest spills to memory-mapped files
   in the sandbox's temp folder. This is how 100 MP fits the 2 GB cap (peak went from ~2.1 GB to ~1.5 GB).
3. **The app references Engines.Images**, but only for the declared pairs. An architecture test
   ensures it never references ImageMagick, and a run confirmed no ImageMagick DLL loads in the app.
4. **UI keyboard tests** feed keys into the input path *after* the OS hook (through test buttons), so
   they never inject real keystrokes into your desktop. The hook itself is covered by your Phase 0
   run and the manual checks.
5. A new error code, `AllowanceExhausted`, plus its message, for the Phase 7 gate (the Phase 1 gate always allows).
6. Versions: Magick.NET **14.17.2** (15.0.0 was 8 days old), PDFsharp **6.2.4**, FlaUI 5.0.0 (test only).

## Bugs found and fixed while building (worth knowing)

- The job object's CPU limit counted a reused worker's whole lifetime, so it would have killed
  later conversions. It's now set per conversion.
- A worker created suspended could be orphaned if joining the job failed. It's now terminated
  directly; found as a real orphan from an earlier test run.
- PDF output failed over the worker pipe (PDFsharp needs a seekable stream). Engine tests now use
  forward-only streams like production.
- WPF silently registers its own drop target on every window; ours replaces it on the wheel.
- ImageMagick reads HTTPS URLs and bridges to an installed Ghostscript by default. Both are blocked
  by `policy.xml`, with tests.

## Open risks and decisions for you

1. ~~**.NET 8 support ends in November 2026**~~ **Resolved 2026-10-19: retargeted to .NET 10 (LTS)**, see the decision log. Original note: (about 3 weeks from now). The stack in CLAUDE.md says
   .NET 8; moving to .NET 10 (LTS) should be decided before release. It's mostly a retarget plus a
   test run.
2. **HEVC patents** from shipping libde265 for HEIC input (decision D-a, recorded as an open risk).
3. **librsvg 2.40.20 (2017)** inside Magick.NET is old. It's mitigated by the SVG sanitiser and the
   sandbox. Upgrade when Magick.NET updates it.
4. **LGPL compliance** (libheif, libde265, librsvg, glib, …): notices ship, but before selling you
   still need a source offer and a legal check.
5. **Unsigned executables with global hooks** may trigger SmartScreen or antivirus warnings. Code
   signing is a Phase 7 decision.
6. Running from a **network share or USB stick** may fail, because the sandbox must set permissions
   on the folder (manual check I6).
7. Truncated JPEGs are detected from ImageMagick's warning text, which may change across versions;
   a test will catch that.
8. **Uninstall** must remove the Run key and the AppContainer profile (Phase 7 installer; see the runbook).
9. The CI UI tests need an interactive desktop on the GitHub runner. That hasn't been checked
   because no CI has run yet: the repo has no GitHub remote.

## Known issues after the owner's manual test

| # | Issue | Status |
|---|---|---|
| K1 | **Undo**: no Undo button appeared in the notification (manual test 8) | **Closed 2026-10-21.** Re-enabled 2026-10-21 (c8c0ad0) and passed the owner's manual re-test (M6, all four checks) on Windows 11 x64. The failure was not reproduced: when a new UI test runs a real batch through the production `ConversionService`, the button appears and Undo recycles the output. The old test had only fed a ready-made summary to the window. Likely cause: the notification closes itself after 12 s. Added a tray-menu "Undo last conversion" that stays available until the next batch, plus count-only log lines ("undo offered", "undo from notification/tray") |
| K2 | A sideways photo stayed sideways (manual test 4) | **Fixed** (see below). Still to confirm whether the test photo had an EXIF tag at all |

### Orientation fix (K2)

New tests cover all 8 EXIF orientation values, from JPEG, TIFF and WebP, to all 6 output formats
(250 cases), checked with libvips for upright pixels and for no remaining rotation tag. EXIF
handling was already correct, and so was the HEIC/AVIF container (`irot`) path. **Bug found:** XMP
`tiff:Orientation` (written by Windows, Lightroom and phone editors) was carried into the output
unchanged, so XMP-aware viewers rotated the already-upright output again. Now every EXIF and XMP
orientation record is reset to 1 after rotating. With the fix disabled, 27 of the new tests fail.

### Found after Phase 1 (fixed 2026-10-24)

TIFF outputs converted from sources with EXIF orientation 7 (JPEG, WebP) carried a leftover
ImageMagick page offset as TIFF XPosition/YPosition (0.56 inch). The pixels were correct. The offset
is now reset after auto-orienting, and a test reads PNG oFFs/vpAg and TIFF positions for all 8
orientations.

### HEIC input with real iPhone-style files (AC1, previously open)

Three real HEIC files (4032×3024 HEVC grids, `irot` + EXIF orientation, Display P3) are kept
**local-only** in `fixtures-local/heic/` because their license is unknown (git-ignored; source
recorded in `docs/LOCAL_FIXTURES.md`). `check.ps1` runs their tests whenever the files are present
and prints a visible SKIPPED line otherwise (e.g. CI). 23 tests cover all 3 files × 6 outputs:
independent decode of every output (libvips / PdfPig), upright 3024×4032 (from libvips' independent
read of the HEIC header), no rotation metadata, untagged sRGB, no GPS, P3→sRGB matching libvips +
LittleCMS within 3 levels at 25 points, and one run through the sandboxed worker. **No independent
HEVC pixel decoder exists on this PC**, so content-upright (not 180°) and natural colour are manual
checks (section H).

**Two privacy bugs found with these files, now fixed (with committed regression tests):**
1. iPhone's `GPSHPositioningError` tag (unknown to Magick.NET) survived GPS removal in JPG/WebP.
   Unnamed tags in the GPS id range are now removed too. (Magick.NET's `ExifProfile.Parts` and
   `AllowedIfds` were tested and do *not* drop the GPS section; not used.)
2. ImageMagick copies EXIF values (including GPS) into **PNG text chunks** (`exif:GPSLatitude`, …),
   so location survived in every PNG output. These properties are now removed with the GPS data. It
   affected any GPS photo → PNG, not only HEIC; the new test fails without the fix.

Also: a near-full system drive (0.3 GB free) made the 100 MP test fail as "out of memory", because
ImageMagick's disk-backed pixel cache had no room. Not a code bug; ~3.5 GB of regenerable build
output was cleared.

### .NET 10 retarget (2026-10-19)

All projects target `net10.0` / `net10.0-windows` (SDK 10.0.402, runtime 10.0.13). No behaviour or
code changes, with two exceptions found while doing it:
- The .NET 10 SDK audits indirect packages and flagged `System.Security.Cryptography.Pkcs` 8.0.1
  (via PDFsharp; two DoS advisories from 2026-10-13). Pinned to the patched 8.0.2 (owner-approved).
- Parallel creation of the same new AppContainer profile fails inside Windows (reproduced; .NET 10's
  test scheduling exposed it). Profile creation is now serialised with a named mutex, which also
  covers the app and `--self-test` starting together on a fresh PC. Regression test added.
- The WinForms DPI analyzer was renamed (WFAC010 → WFO0003); same documented suppression.

## What you need to do

1. Run [PHASE1_MANUAL_CHECKS.md](PHASE1_MANUAL_CHECKS.md): sections M, R, S, A on your PC, then I and E
   with the packages from `./scripts/publish.ps1` on clean Windows 10 and 11 VMs and ARM64 if you
   have one.
2. Send 2–3 iPhone HEIC files (GPS removed) so the HEIC tests can be added.
3. Decide: .NET 10 retarget (risk 1), and confirm deviations 1–6.
