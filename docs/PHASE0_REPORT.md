# Phase 0 report — interaction spike

**Tested by:** owner, on Windows 11 x64 build 26300, single machine.
**Spike commit:** `f895cd8`. Log excerpt: 9 wheel openings, 13:09–13:55 on test day.
**Recommendation:** **Continue with the drag-to-wheel design.** The fallback (floating drop zone
plus right-click menu) isn't needed, as long as the remaining untested items (Windows 10,
ARM64, mixed DPI, more drag sources) don't show a blocker.

"Untested" means nobody ran it. It does **not** mean pass.

## Results against SPEC.md section 4

| # | Criterion | Result | Evidence |
|---|---|---|---|
| 1 | Detect a file drag (low-level mouse hook, button down plus movement past the drag threshold) | **Pass** (Win 11 x64) | Every drag the owner tried was detected. Threshold 4×4 px from `SM_CXDRAG`/`SM_CYDRAG`. |
| 2 | Detect a **tap** of the configured modifier during the drag | **Pass for Shift and Ctrl**. **Alt: untested** | Log shows Shift and Ctrl taps opening the wheel. Alt was never selected. |
| 3 | Transparent, topmost, **non-activating** overlay under the cursor | **Pass** (single monitor) | All 9 focus checks: "foreground window unchanged (OK)". Owner confirms focus was never stolen. |
| 4 | Overlay is an OLE drop target and reads CF_HDROP on DragEnter | **Pass for real files**. **Known gap for web content** | Explorer and one other app delivered file paths. A web-page image drag offered `FileDrop`, but reading it failed with `0x80040064` (`DV_E_FORMATETC`, "invalid FORMATETC"), so 0 files. See finding F2. |
| 5 | Drop delivers the paths | **Pass** | Single-file drops on PNG, PDF, WEBP, AVIF. A 3-file multi-select dropped on JPG gave all 3 paths. Owner verified the paths were correct. |
| 6a | Cancelling leaves no side effects | **Pass** (Esc) | "Esc pressed: wheel cancelled, no files touched." A drag that ended off the wheel closed it cleanly. |
| 6b | Dragging normally (no tap) never changes Explorer's behaviour | **Untested** | Not reported. Holding Shift for the whole drag is also untested. |
| 7 | Test sources: Explorer, Desktop, browser downloads list, email client | Explorer: **pass**. One other app: **pass**. Desktop, browser downloads, email: **untested** | The other app offered `DragContext, DragImageBits, FileDrop`, which looks like a Chromium/Electron source. The app wasn't named in the report. |
| 7 | Single and multi-monitor; mixed DPI (100% and 150% or more) | Single monitor: **pass**. Multi-monitor and mixed DPI: **untested** | — |
| — | Windows 10, ARM64 | **Untested** | — |
| — | Elevated (admin) windows | **Untested** | Expected not to work. It's a documented limitation and won't be worked around in v1. |

### Pass criteria

| Criterion | Result |
|---|---|
| Wheel opens within 150 ms of the tap | **Pass.** First frame 4.6–11.8 ms after the tap (median 5.3 ms, 9 samples). The hook→UI-thread hand-off took 0.5–1.3 ms. Both are far under 150 ms. |
| Drops deliver correct paths | **Pass** for real files on disk. |
| No crashes | **Pass.** No crash lines in the log. |
| No stuck hooks | **Pass (observed).** Nothing got stuck. The status-line counters (callback errors, dropped events) weren't reported. |
| No stolen focus | **Pass.** 9 of 9 focus checks OK. |

### Modifier keys (SPEC section 4, "Modifier conflicts")

- **Shift and Ctrl** both open the wheel reliably as a tap. Shift is the provisional default.
- **Alt:** untested. Expected risk: releasing Alt alone can activate the menu bar of the app
  under the cursor.
- **Explorer's own drag cursor while tapping, and whether our Copy effect overrides it over the
  wheel:** untested (checklist items B1/B2 weren't reported).
- Explorer offered **Copy | Link** as allowed effects. The web drag offered **Copy | Move | Link**.
  The spike only ever answers Copy, so even a source that allows Move never deletes the original.

## Findings to carry into Phase 1

- **F1. Latency is a non-issue.** About 5 ms is roughly 30× under budget. Phase 1 can afford to
  build the wheel's contents on open without hurting the 150 ms target.
- **F2. Drags without real files.** A web-page image drag advertises `FileDrop` but fails with
  `DV_E_FORMATETC` when it's read. Such sources also offer `FileGroupDescriptorW`/`FileContents`
  (virtual file), URL and HTML formats. → Decisions 2–4 below.
- **F3. Repeated reads (spike bug).** The spike read the drag data again on every WPF `DragEnter`
  routed event. WPF raises one each time the pointer crosses into a child element (each segment,
  the hub), which is why the error was logged about 40 times. → Decision 5: read once per wheel
  session, cache the result, log once.
- **F4.** Explorer's drag source includes `FileGroupDescriptorW` and `FileContents` alongside
  `FileDrop`, so "virtual file formats present" alone does **not** mean "no real files". Phase 1
  decides from a non-empty CF_HDROP list.

## Decisions recorded in CLAUDE.md

1. Default wheel key is Shift (provisional). Ctrl is a Settings option. Alt is excluded unless it tests clean.
2. Phase 1 converts only real files on disk (a non-empty file-drop list). Web-page drags and
   anything without a real path show a short message ("Save the file first, then drag it") and
   offer no conversions.
3. Never fetch a URL from a drag. The offline guarantee stays intact.
4. Virtual files (email attachments and similar) are out of scope for Phase 1 and need their own spike later.
5. Read drag data once on DragEnter, cache the result (including a failure), and log it once.
   No retry loops, no per-mouse-move reads.
