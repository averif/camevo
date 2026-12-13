# Phase 2 — manual checks

**Owner result, 2026-12-13.** All applicable checks in W, K, C, H and D passed on the
owner's PC, including the shortcut fallback. For the separate clean-machine check
(T-M13), use the matching folder from `./scripts/publish.ps1` on Windows 10 and 11
as a standard user. Run the [self-test](RUNBOOK.md), then drag files from Explorer
and the Desktop, tap Ctrl, hover a tool and drop on a preset. Record OS and CPU separately.

**Before you start:**

- Quit any running WheelConvt (tray icon → Quit).
- Run the new `artifacts\publish\win-x64\WheelConvt.exe`.
- Use copies of real photos, not your only originals.
- If something looks wrong, send the lines from `%LOCALAPPDATA%\WheelConvt\logs\wheelconvt.log`.
  They hold counts and codes only, no file names.

## W. File tools wheel

| # | Do | Expect |
|---|---|---|
| W1 | Drag one JPG from Explorer, tap **Ctrl** | The File tools wheel: Compress, Resize, Crop, Rotate / Flip, Strip metadata (no Combine for one file). Centre: "1 file" |
| W2 | Hover each tool | It highlights; an outer ring shows its choices (e.g. Resize: 50%, 25%, 3840 px…); the centre shows the tool's name |
| W3 | Move from a tool **outwards** onto one of its choices | The choices fan out **centred on the tool**. The tool stays highlighted while you cross the gap; the choice highlights; the centre shows it |
| W4 | Drop on **Rotate / Flip → 90° right** | A notification "Rotate / Flip: done."; `name (rotated).jpg` next to the original, turned right; the original unchanged |
| W5 | Drop on **Compress** itself (not a choice) | "Compress: done." and `name (compressed).jpg`, or, if it couldn't be made smaller, "1 skipped: Already as small as possible" and **no** new file |
| W6 | Select 3 images, tap Ctrl, drop on **Combine to PDF** | One PDF named after the first image in name order, e.g. `IMG_0001 (combined).pdf`; "Combined 3 images into a PDF." |
| W7 | Do W6 with one broken image among them (rename a .txt to .jpg) | The PDF has the good images; the notification says "1 failed: This file looks damaged…" |
| W8 | After W4 or W6, click **Undo** (or tray → Undo last conversion) | Only the new file goes to the Recycle Bin; the originals stay |
| W9 | Keyboard: drag, tap Ctrl, press **→** until Resize, **↑** into its ring, **→** to another size, **Enter** | That size is used (`name (1280 px).jpg` etc.); release the mouse afterwards. **↓** goes back from the ring to the tool |
| W10 | Drag, tap Ctrl, press **Esc** | Wheel closes; Explorer cancels the drag; nothing is created |
| W11 | Drag an SVG, tap Ctrl | Only Resize, Crop, Rotate / Flip |
| W12 | **Re-test of the Crop bug (K7).** Crop: move out of its slice, then drop on **each** of 1:1, 4:3, 3:2, 16:9, 9:16 in turn (one drag each) | Every one can be highlighted and dropped on; `name (cropped).jpg` has that shape |
| W13 | Same for **Resize** (6 choices) and **Rotate / Flip** (5): reach the first and the last choice of the fan | Reachable without the highlight jumping to another tool; output names `(640 px)`, `(flipped)` etc. |
| W14 | With a fan open, slide the pointer sideways through the **outer half** of a neighbouring tool, then dip into the **inner half** near the centre | Outer half: your tool stays. Inner half: the neighbour takes over. Centre: nothing highlighted |
| W15 | **Arrow keys during a drag:** hover a choice, keep the mouse **still**, press → once, then **Enter** | The highlight moves to the next choice and stays there (it must not jump back); Enter runs it. Note: **releasing the mouse** runs whatever is under the pointer, not the key choice |

## K. Two keys, and Ctrl during a drag (plan section 7, C1–C7)

| # | Do | Expect / note what you see |
|---|---|---|
| K1 | Drag, tap **Shift**, then tap **Ctrl**, then Shift again | The wheel switches each time, in place, with the same files |
| K2 | **Explorer's cursor while you tap Ctrl** over a folder, then over the wheel | Tell me what the cursor shows (it may flash "+ Copy to" while Ctrl is down). Over the wheel it shows Copy |
| K3 | Drag normally and release on a folder **without** tapping anything | Explorer moves/copies exactly as without the app |
| K4 | Hold **Ctrl** for the whole drag and drop on a folder | Explorer copies (its normal Ctrl behaviour); no wheel opens |
| K5 | Press Ctrl **before** starting the drag (Ctrl+click), then drag | No wheel (a key held before the drag never counts); Explorer may toggle the selection as usual |
| K6 | Hold Shift and tap Ctrl during a drag (Ctrl+Shift = Explorer's "create shortcut") | No wheel opens |
| K7 | Settings → File tools key **Shift** while Conversions is Shift, Save | Refused: "The two wheels need different keys." |
| K8 | Settings: set Conversions **Ctrl** and File tools **Shift**, Save | Tapping Ctrl opens Conversions, Shift opens File tools; the tray tooltip names both |
| K9 | Settings → Compress default **Smallest**, then drop on Compress itself | A smaller result than with Smaller |

## C. Custom dialogs and the crop selector (T9)

"Custom…" is the last choice on the ring of Compress, Resize, Combine, and Crop (Crop: one file only).
Its dialog opens after you drop (or press Enter and then let go of the mouse).

| # | Do | Expect |
|---|---|---|
| C1 | Drag a JPG, tap Ctrl, drop on **Resize → Custom…** | The Resize dialog opens on the monitor you dropped on and has the focus. Explorer is not stuck |
| C2 | Choose **Width and height**, type width 800, leave height empty, keep "Keep aspect ratio" ticked, OK | `name (800 px wide).jpg`, 800 px wide, same shape. A photo already narrower than 800 is skipped ("already small enough") |
| C3 | Untick "Keep aspect ratio", type 800 × 800, OK | `name (800×800).jpg`, stretched to a square |
| C4 | Type 0, letters, or 99999 in any box, OK | A short red message; nothing runs; the dialog stays open |
| C5 | Open Resize → Custom… again | It starts with what you used last time |
| C6 | Drag 2 JPGs, **Compress → Custom…**, "Aim for a file size of" 200 KB | Each output at or under about 200 KB, or a note if that wasn't reachable |
| C7 | Drag a JPG and a PNG, Compress → Custom… | "Aim for a file size" is greyed out, with a note why |
| C8 | Drag 3 images, **Combine to PDF → Custom…**, move the last one to the top, A4, OK | One PDF, pages in your order, named after your first page |
| C9 | Drag one **sideways phone photo**, **Crop → Custom…** | The selector shows it **upright**; "Selected: … of W × H px" shows the real size |
| C10 | Drag a rectangle, move it, resize it from a corner, try each Shape | It follows the mouse; with a shape it keeps that shape and stays inside the picture |
| C11 | Use the keyboard only: arrows, Shift+arrows, Tab to the boxes, type values, Enter | Arrows move, Shift+arrows resize, the boxes update; Enter crops |
| C12 | Check the result of C10/C11 | `name (cropped).jpg` shows exactly the area you selected, upright; the original is unchanged |
| C13 | Crop → Custom… on a **huge panorama** and on a **broken download** | Panorama: a preview within a few seconds. Broken file: "The preview couldn't be made…" and nothing written |
| C14 | Open the crop selector and close it with Esc or the window's X **while** "Preparing the preview…" shows | Closes at once; nothing written; WheelConvt keeps working |
| C15 | Narrator on: open each dialog | Fields, buttons and the crop area are read with their names; errors are read out |
| C16 | High contrast on: open each dialog and the selector | Everything readable; the selection frame is visible |

## H. Selection hotkey (T10)

Select files in File Explorer or on the desktop, then press **Ctrl+Alt+Space** (no dragging). If another
app already uses Ctrl+Alt+Space, WheelConvt uses **Ctrl+Alt+Shift+Space** instead and says so once when it
starts; use that shortcut below.

| # | Do | Expect |
|---|---|---|
| H1 | Select 2 JPGs in File Explorer, press Ctrl+Alt+Space | The Conversions wheel opens at the pointer (or the window's centre if the pointer is elsewhere) and has the focus: File Explorer's selection does **not** move when you press the arrows |
| H2 | Choose with the arrows and Enter | It converts; the wheel closes; File Explorer has the focus again |
| H3 | Open it again and **click** a format | Same as H2, by mouse |
| H4 | Open it, tap **Ctrl** | It switches to the File tools wheel; tap Shift to switch back |
| H5 | Open it, press Esc | Closes; nothing is created; File Explorer has the focus |
| H6 | Open it, then click another app's window (or Alt+Tab) | The wheel closes; the app you clicked keeps the focus |
| H7 | **Windows 11 tabs:** two tabs, select files in the second, press the shortcut | Uses the files of the tab you're looking at. Then try with the first tab active |
| H8 | **Desktop:** select files on the desktop, press it | Opens the wheel for them |
| H9 | Select a folder; select a phone or zip folder's contents; select nothing; have Notepad in front | "Folders aren't supported yet." on the wheel; "These items aren't saved as files…"; "Nothing is selected…"; "Select files in File Explorer first…" in the notification |
| H10 | Settings → Selection shortcut: click the box, press Ctrl+Alt+K, Save; try it | The new shortcut works and the old one doesn't |
| H11 | Settings: press Alt+Space in the box and Save; then a shortcut another app uses (for example one you've set in another tool) | Refused with a short message each time |
| H12 | Untick "Open the wheel for the files selected…", Save, press the old shortcut | Nothing happens |
| H13 | If you use a keyboard layout with AltGr (Polish, German…): type characters such as ą or @ in Notepad | They still type (Ctrl+Alt+Space should not clash; tell me if any letter does) |
| H14 | Press the shortcut while a slow or busy File Explorer window is in front | Either the wheel, or "File Explorer didn't answer" within about a second; WheelConvt never freezes |
| H16 | (Your PC, where another app has Ctrl+Alt+Space.) Quit WheelConvt, delete `%APPDATA%\WheelConvt\settings.json` (or set the shortcut back to Ctrl+Alt+Space in Settings and restart), start WheelConvt | Once: "Another app already uses Ctrl+Alt+Space, so WheelConvt uses Ctrl+Alt+Shift+Space instead…"; Settings shows Ctrl+Alt+Shift+Space; it works; the message doesn't come back on the next start |
| H15 | Open the wheel with the shortcut, then make another window come to the front without clicking (e.g. a notification you click) | The wheel closes within about half a second; it never stays on screen without the focus |

## D. Displays and accessibility

| # | Do | Expect |
|---|---|---|
| D1 | Open the File tools wheel near each screen edge and corner, and reach a choice on the far side of a tool | The whole wheel stays on screen; the choices are reachable there too |
| D2 | Second monitor; 100% + 150% scaling | Both rings sized and placed correctly; hovering a choice hits what you see |
| D3 | High contrast on | Both rings readable with outlines |
| D4 | Narrator on, File tools wheel, arrows | Narrator reads tool names, and "Resize: 50%" style names in the ring |
| D5 | Long names ("Strip metadata", "Combine to PDF", "Flip horizontal") | Fit inside their segments (may wrap to two lines) |
