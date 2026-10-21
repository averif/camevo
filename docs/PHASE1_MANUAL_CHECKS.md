# Phase 1 — manual checks (the app, after slice 9)

Automated tests cover the logic, the sandboxed worker, the conversions and the windows (UI
Automation). They can't drag files across your desktop or look at the screen. Please run these
and send back the results with `%LOCALAPPDATA%\WheelConvt\logs\wheelconvt.log` (it contains no
file names unless you turn on debug logging).

## Before you start

1. **Quit the Phase 0 spike** (`WheelConvtSpike.exe`, still running since 13:09). Two apps hooking
   the same gesture would both open a wheel.
2. Run the app (no admin):

   ```powershell
   dotnet run --project src/App -c Release
   ```

   A ring icon appears in the notification area (it may be under the ^ arrow). The first start
   takes a few seconds (one-time sandbox setup); later starts are faster.
3. Use copies of images in a test folder (the app never changes originals, but be safe).

Mark each row **Pass / Fail / Untested** with a short note.

## M. Core flow

| # | Check | Expected |
|---|---|---|
| M1 | Drag a PNG from Explorer, tap Shift | Wheel opens under the cursor: JPG, WEBP, TIFF, AVIF, PDF (no PNG, no HEIC). The centre says "1 file" |
| M2 | Hover each segment | It highlights; the centre shows its name; the cursor shows Copy (+) over segments and "no" over the centre |
| M3 | Drop on JPG | Wheel closes; a notification bottom-right shows progress then "Converted to JPG."; `name.jpg` appears next to the original; the original is unchanged |
| M4 | Do M3 again | New file is `name (1).jpg`; nothing is overwritten |
| M5 | Click **Show in folder** | Explorer opens with the new file selected |
| M6 | Convert a file, click **Undo** in the notification. Convert again, close the notification (or wait for it to close), then tray icon → right-click → **Undo last conversion** | **PASSED 2026-10-21** (owner, Windows 11 x64, all four checks). Both times: the new file goes to the Recycle Bin (restorable) and the original is unchanged. The notification says "Moved 1 file(s) to the Recycle Bin." The tray item is greyed out before any conversion, after an Undo, and while a batch runs. If Undo doesn't appear, send the lines starting with "undo" from the log (they hold counts only) |
| M7 | Drag, tap Shift, use **→ / ←** then **Enter** | Highlight moves around the ring; Enter converts the highlighted format; the wheel shows "Converting…" until you release the mouse; releasing over the wheel does nothing else |
| M8 | Drag, tap Shift, press **Esc** | Wheel closes, Explorer cancels the drag, no file created |
| M9 | Drag, tap Shift, release on the centre, or away from the wheel | Nothing is converted; the wheel closes within about 1 s. Released over a folder, Explorer does its normal move or copy |
| M10 | Select 5 images of different types (JPG, PNG, WebP, …), drag, tap, drop on WEBP | One notification for the batch; summary counts are right; files already WebP are "skipped" |
| M11 | Include a broken image (rename a .txt to .jpg, or cut a JPG in half) in a batch | Others convert; the summary says "1 failed: This file looks damaged…" |
| M12 | Start a large batch (e.g. 20 big photos → AVIF), click **Cancel** in the notification | Stops within a couple of seconds; no half-written files; already-finished files stay |
| M13 | Drag a folder, tap Shift | Wheel says "Folders aren't supported yet." and offers nothing |
| M14 | Drag an image from a web page (not the downloads list), tap Shift | Wheel says "Save the file first, then drag it." and offers nothing |
| M15 | Drag a GIF or a text file | "No supported images." |
| M16 | Hold Shift for the **whole** drag (Explorer's move) | No wheel; Explorer moves as usual |
| M17 | Normal drag without tapping | Explorer behaves exactly as without the app |

## R. Real-world files

| # | Check | Expected |
|---|---|---|
| R1 | iPhone **HEIC** → JPG and PNG | Correct colours (not washed out or oversaturated), upright, no location data (check Properties → Details) |
| R2 | Phone photo shot sideways (EXIF rotated) → PNG | Output is upright |
| R3 | **CMYK** JPEG (print file) → PNG | Colours look right, not inverted |
| R4 | Transparent PNG → JPG | Transparent areas become white |
| R5 | Transparent PNG → WebP / AVIF / TIFF | Transparency kept |
| R6 | Multi-page TIFF (scanner) → PDF | One PDF page per TIFF page |
| R7 | Huge panorama (50 MP or more) → WebP | Converts (may take a while); the app stays responsive |
| R8 | SVG (e.g. a logo) → PNG | 2048 px on the long side; looks right |
| R9 | Partially downloaded file (cancel a download half-way) | "This file is incomplete…" |

## H. Real HEIC files (by eye: what the automated tests can't prove)

The automated tests already prove that, for the three files in `fixtures-local/heic`, every output
format decodes, is 3024×4032 (portrait), carries no rotation or GPS, is untagged sRGB, and matches
an independent P3→sRGB conversion. They can't prove the picture isn't **upside down** (same size)
and can't look at it, because no independent HEVC decoder is available on this PC.

Convert each of `classic-car.heic`, `old-safe-wall.heic` and `greyhounds-looking-for-a-table.heic`
to **JPG** and **PNG** with the wheel, then open them in Photos:

| # | Check | Expected |
|---|---|---|
| H1 | Classic car | Upright (portrait), car the right way up, not mirrored |
| H2 | Old safe in the wall | Upright, any lettering readable (not mirrored) |
| H3 | Greyhounds | Upright: dogs' heads up, table level (this one is stored rotated the other way, `irot` 90°) |
| H4 | Colours of all three vs. the same photo on a phone or on heic.digital | Natural, not washed out or oversaturated |
| H5 | Properties → Details of each output | No GPS / location section |

## S. Settings and tray

| # | Check | Expected |
|---|---|---|
| S1 | Tray icon → right-click → **Settings…** | Settings window. Change JPG quality to 50, Save, convert → smaller file |
| S2 | Wheel key → **Ctrl**, Save | Tapping Ctrl opens the wheel; Shift doesn't. Tooltip shows Ctrl |
| S3 | Output → **In this folder** + Browse | New files land in that folder |
| S4 | Output folder you can't write to (e.g. `C:\Windows`) | Conversion fails with "Couldn't save… choose an output folder in Settings" |
| S5 | **Remove location** on (default) vs off with a GPS photo | Location removed vs kept in the output's Properties → Details |
| S6 | **Start with Windows** on, sign out and in | App starts in the tray |
| S7 | Tray menu with the keyboard: **Win+B**, arrows to the icon, menu key, arrows, Enter | Menu items work without a mouse |
| S8 | **How to use…** | Help text, including the admin-window limitation and the privacy statement |
| S9 | **Quit**, then drag and tap | Nothing happens; no WheelConvt processes remain in Task Manager |

## A. Accessibility and displays

| # | Check | Expected |
|---|---|---|
| A1 | High contrast (Left Alt + Left Shift + Print Screen), open the wheel | Wheel uses system colours with visible outlines; still readable |
| A2 | Narrator on (Ctrl+Win+Enter), open the wheel, use the arrows | Narrator announces the highlighted format (e.g. "PNG") |
| A3 | Screen edges and corners: tap with the cursor at each edge and corner, incl. next to the taskbar | The **whole** wheel stays on screen (it moves inward) |
| A4 | Second monitor; mixed scaling (100% + 150%) | Wheel is placed and sized correctly on both; the cursor-to-segment hit area matches what you see |
| A5 | Wheel opens quickly | The log line "wheel opened in N ms" stays well under 150 ms |
| A6 | Focus | The window you dragged from keeps focus (title bar stays active) |

## I. Install on clean machines (AC8): use the slice 10 packages

Build them with `./scripts/publish.ps1`, then copy the whole folder to the other PC (USB stick or
zip). There's no installer yet (Phase 7); nothing needs admin rights or .NET.

| # | Machine | Steps | Expected |
|---|---|---|---|
| I1 | Windows 11 x64 (clean VM), standard user | Copy `artifacts\publish\win-x64`, run `WheelConvt.exe --self-test` in a terminal, then `echo %errorlevel%` | `0`, and the log says `self-test: PASS` |
| I2 | Same | Run `WheelConvt.exe`, do M1, M3, M8 | As above |
| I3 | Windows 10 22H2 x64 (clean VM), standard user | Same as I1 and I2 | Same |
| I4 | Windows on ARM64 (e.g. Snapdragon) | Copy `artifacts\publish\win-arm64`; same as I1 and I2 | Same. **I haven't run the ARM64 build**, only checked that it's a real ARM64 build |
| I5 | Any | Copy the folder to a path with spaces or non-English letters (e.g. `Desktop\Ünïcode test`) | Self-test passes |
| I6 | Any | Run from a USB stick or a network share | Note what happens (the sandbox must set permissions on the folder; a share may refuse) |

## E. Elevated windows (documented limitation)

| # | Check | Expected |
|---|---|---|
| E1 | Explorer or Notepad running as administrator: drag from it, tap Shift | No wheel (Windows blocks it). Nothing gets stuck; normal dragging still works afterwards |

## Still pending from Phase 0 (spike checklist P1–P13)

The Alt key (not offered in the app until it tests clean), plus email attachments and the browser
downloads list (also covered by M14 here).
