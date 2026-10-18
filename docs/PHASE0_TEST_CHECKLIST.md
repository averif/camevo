# Phase 0 spike — manual test checklist

The spike is throwaway code in `spike/`. It converts nothing and never modifies files. It proves
(or disproves) the drag → tap → wheel → drop interaction on real Windows (SPEC.md section 4).

## Run it

```powershell
dotnet run --project spike/Spike.App -c Release
```

Or build once with `dotnet build -c Release` and run
`spike\Spike.App\bin\Release\net8.0-windows\WheelConvtSpike.exe` (no admin).

The window shows a live log. The same log (timings and counts only, **no file names or paths**)
is saved to `%LOCALAPPDATA%\WheelConvtSpike\spike.log`. Dropped paths appear only in the
"Last drop" box on screen so you can check them.

**Gesture:** press the left button on a file and start dragging. While still holding the button,
**tap** the wheel key: press and release within 400 ms, with no other key in between. Holding
the key longer counts as Explorer's normal move/copy modifier, not a tap.

**If anything gets stuck:** release the mouse button (the wheel closes within about 0.7 s),
press Esc, or click **Quit**. Ending the process in Task Manager also removes the hooks, because
Windows drops them when the process exits.

## What to send back

For each row, write Pass or Fail and a note. After testing, send me `spike.log` (it contains
no file names) together with your notes.

### A. Core pass criteria (SPEC section 4)

| # | Check | Result | Notes |
|---|---|---|---|
| A1 | Drag a file from Explorer and tap Shift: the wheel appears centered under the cursor | | |
| A2 | Log line "Wheel opened … first frame N ms [PASS]": is N ≤ 150 ms? Record a typical N | | |
| A3 | Drop on a segment: "Last drop" shows that segment and the **correct full path(s)** | | |
| A4 | Multi-select 3–5 files, drag, tap, drop: every path is listed | | |
| A5 | Drop on the center (hub): logged as ignored, nothing happens | | |
| A6 | After any drop on the wheel, the **original file is still in its folder**, unchanged (not moved, not deleted) | | |
| A7 | A normal drag **without** a tap behaves exactly as before (move/copy into another folder works as usual) | | |
| A8 | Hold Shift for the whole drag (Explorer's "move"): the wheel does **not** open and Explorer moves as usual | | |
| A9 | Tap, then press Esc: the wheel closes, Explorer cancels the drag, nothing is created | | |
| A10 | Tap, then release the mouse away from the wheel (on the desktop or a folder): the wheel closes within about 1 s; note what Explorer did with the file | | |
| A11 | "Focus check" lines say "unchanged (OK)" and the window you were in keeps its focus and title-bar color | | |
| A12 | After 20 or more drags, typing and clicking work normally everywhere (no stuck keys, no invisible area blocking clicks). Status line: callback errors 0, dropped events 0 | | |
| A13 | Quit, then drag normally: nothing from the spike remains | | |

### B. Modifier keys (decides the defaults, SPEC section 10.2)

Use the radio buttons to switch keys. For each key, tap it during an Explorer drag and note the details.

| Key | Wheel opens reliably? | What Explorer's cursor shows while you tap (Move / Copy / Link badge flicker?) | Any side effect? (e.g. Alt opens a menu, Ctrl+drag makes a copy) | Comfort (1–5) |
|---|---|---|---|---|
| Shift | | | | |
| Ctrl | | | | |
| Alt | | | | |

Also note:
- **B1.** Over the wheel, what cursor do you see: a "+ Copy" badge, a "no" sign, or something else? Does Explorer's drag image (file thumbnail) stay visible over the wheel?
- **B2.** Over a segment vs over the hub: does the cursor change (Copy on a segment, "no" on the hub)?

### C. Drag sources

| Source | Wheel opens | Drop gives paths | Formats line in log | Notes |
|---|---|---|---|---|
| Explorer window | | | | |
| Desktop | | | | |
| Browser downloads list (Chrome / Edge) | | | | |
| Email client attachment (Outlook / Thunderbird / Mail) | | | | Attachments often have **no** file path (FileGroupDescriptor). Note the formats |
| Elevated window (Explorer or an app run as admin) | | | | Expected not to work. That's a known limitation |

### D. Displays

| Setup | Wheel position correct | Size looks right | Notes |
|---|---|---|---|
| Single monitor at 100% | | | |
| Single monitor at 150% or more | | | |
| Two monitors, drag ending on the second | | | |
| Two monitors with different scaling (100% + 150%) | | | |
| Tap near a screen edge or corner | | | Part of the wheel may be off-screen (known; Phase 1 decides how to handle it) |

### E. Machines (as available)

| Machine | Result |
|---|---|
| Windows 11 x64 (your PC) | |
| Windows 10 22H2 | |
| ARM64 | |
| Swapped mouse buttons (left-handed setting) | |

## After testing

I'll write the Phase 0 report against every pass criterion and recommend either continuing
with the drag wheel or switching to the fallback (floating drop zone plus right-click menu).
The decision goes into CLAUDE.md's decision log.
