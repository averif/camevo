# Pending manual checks (carried over from Phase 0)

These were not covered in the Phase 0 test. All of them except screen edges can be run **now**
with the existing spike. The spike only reads paths; it never converts or changes files.

Run on your PC:

```powershell
dotnet run --project spike/Spike.App -c Release
```

To build for **another PC** (no .NET needed there, no admin), make a self-contained folder:

```powershell
dotnet publish spike/Spike.App -c Release -r win-x64 --self-contained -o publish/spike-x64
dotnet publish spike/Spike.App -c Release -r win-arm64 --self-contained -o publish/spike-arm64
```

Copy the folder and run `WheelConvtSpike.exe`. Send back `%LOCALAPPDATA%\WheelConvtSpike\spike.log`
(it contains no file names) plus your notes. Mark each row Pass, Fail or Untested.

| # | Check | How | Expected | Result / notes |
|---|---|---|---|---|
| P1 | **Alt key** | Select Alt, drag a file from Explorer, tap Alt | Wheel opens. Note any side effect: menu bar highlights, focus moves, a menu opens after the drop | |
| P2 | **Shift held for the whole drag** | Shift selected. Press Shift *before* or right after starting the drag, hold it, drop into another folder | No wheel. Explorer **moves** the file as usual | |
| P3 | **Normal drag, no tap** | Drag a file into another folder without touching a key | Explorer behaves exactly as without the spike | |
| P4 | **Explorer's cursor while tapping, and over the wheel** | Watch the cursor during the tap and over a segment vs the hub | Note: Move/Copy badge flicker during the tap? "+ Copy" over a segment? Does the file thumbnail stay visible over the wheel? | |
| P5 | **Email attachment** | Outlook (classic or new), Thunderbird or Mail: drag an attachment, tap | Expected in Phase 1: **no conversions** and a "Save the file first" message (virtual file). Record the `formats:` log line | |
| P6 | **Browser downloads panel** | Chrome or Edge: open the downloads list (Ctrl+J), drag a finished download, tap | Paths delivered (it's a real file on disk). Record the `formats:` line | |
| P7 | **Desktop** | Drag a file from the Desktop | Wheel opens; correct path | |
| P8 | **Windows 10 (22H2)** | Copy the self-contained x64 folder to a Windows 10 PC or VM, standard user (no admin) | Starts with no install; P1–P3 behave the same; latency ≤ 150 ms | |
| P9 | **ARM64** | Copy the win-arm64 folder to an ARM64 Windows PC (e.g. Snapdragon) | As P8 | |
| P10 | **Mixed-DPI monitors** | Two monitors, one at 100% and one at 150% or more. Drag on each and across the boundary, then tap | Wheel centred on the cursor on both; correct size on each (the 150% one is physically bigger, same look) | |
| P11 | **Screen edges and corners** | Tap with the cursor 20 px from each edge and in each corner, incl. next to the taskbar | **Spike:** part of the wheel is off-screen (known). Record what you see. Phase 1 (S8) keeps the wheel fully on-screen; recheck then | |
| P12 | **Elevated window** | Run Notepad or an Explorer window as administrator; drag from it | Expected **not** to work (documented limitation). Confirm nothing gets stuck | |
| P13 | **Hook counters** | After all tests, read the status line | Callback errors 0, dropped events 0 | |
