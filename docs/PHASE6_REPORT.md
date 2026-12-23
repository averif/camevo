# File actions on Windows

Drag an item, tap and release Alt, then drop on an action. You can also select
items in Explorer, press the configured selection shortcut (normally
Ctrl+Alt+Space), then tap Alt. Arrows select an action, Enter applies it and
Esc dismisses the wheel. The three wheel keys can be reassigned in Settings.
Each key must be different. A held modifier or chord is not a tap.

Actions operate on the original selection, including folders, unsupported
files and mixed types. A selection with no common conversion opens Actions
automatically. The direct Alt path requires no format probe. A folder is a
single item and is never expanded into a conversion batch. Actions do not use
the conversion allowance or replace the last conversion Undo record.

| Action | Result |
|---|---|
| Share | Review the paths, then choose Share to open the Windows share sheet. Choose a target there or cancel. Available targets and Nearby Sharing depend on Windows and the selection. Some targets do not accept folders. |
| Float | Add references to a small always-on-top shelf. Drag items out to copy. Select and press Delete or Remove to forget references. Closing the shelf clears it. No file is deleted. |
| Copy | Choose a destination folder. Windows handles transfer progress and renames collisions. |
| Move | Choose a destination and confirm. The original location changes. The default confirmation is No. |
| Copy Path | Copy full paths, one per line, in selection order. The clipboard may be visible to other apps. |
| Terminal | Open the first selected folder or the parent of the first file. Prefer Windows Terminal, then Windows PowerShell or Command Prompt. The path is a working directory and never becomes command text. |

## Behavior and limits

The shell is called after the wheel closes. Drag feedback uses Copy so the
source application cannot also delete originals. Windows handles transfer
cancellation and Undo where available. Cancelling a transfer can leave
completed items in the destination. Check both folders before retrying.
Windows shell transfer paths must be shorter than 260 characters. Selecting a
parent and its descendant together, moving into the current folder or placing
a folder inside itself is rejected. Network, cloud and virtual files can be
limited by the source application or Windows.

The shelf is local to the current session. If the original is moved, remove
its stale reference and add the new path. For touch, hold for at least 400 ms
before dragging across the system drag threshold. Explorer and other apps
must provide promoted touch mouse events and a real file drag. Some devices
reserve a long press for a context menu. The shelf supports holding before
dragging with a mouse as well. A normal mouse drag elsewhere needs a key tap.

Windows desktop Share uses
[per-window sharing](https://learn.microsoft.com/en-us/windows/apps/develop/windows-integration/integrate-sharesheet-send)
from the desktop SDK. If the Windows integration is unavailable, the app
displays a message. File selection alone never sends data.

## Verification and manual checks

On Windows x64 the full check passed 1,625 tests with no failures or skips,
including 83 UI tests. Formatting, performance and dependency checks passed.
The standard and private x64 packages passed their worker self-tests. ARM64
was built and checked for required package files on x64.

Automated tests cover key permutations, modifier holds, AltGr-style chords,
touch timing, path handling, temporary mixed file/folder transfers, collision
preservation, action selection by keyboard and simulated drop, shelf deduplication,
the review window, Terminal arguments and acquiring the Windows Share manager
for an unpackaged window. The test host records actions without sharing files
or invoking a terminal.

Manual checks still open

1. Drag a disposable folder and file from Explorer. Tap Shift, Ctrl and Alt.
   Check that a held Alt still allows the normal Explorer gesture. Repeat
   after reassigning the three keys and with the selection shortcut.
2. Float two items. Drag one to a test folder. Hold before dragging to open
   conversions. Repeat on a physical touchscreen. Remove a shelf entry and
   confirm the original is still present.
3. Try Copy and Move with disposable files on another volume. Cancel the
   destination picker and decline a move. Check Windows Undo where available.
4. Review Share and dismiss the native picker. Verify installed targets,
   including Nearby Sharing if configured. Check Copy Path in a text editor
   and confirm the active Terminal directory for a path with spaces.
5. Test standard builds on clean Windows 10 and 11 installations and ARM64.
