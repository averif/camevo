# Runbook

## Everyday commands

| Task | Command |
|---|---|
| Full check (required before every commit) | `./scripts/check.ps1` |
| Unit and engine tests only (any OS) | `dotnet test tests/Core.Tests`, `dotnet test tests/Engines.Images.Tests` |
| Regenerate the conversion matrix doc | `dotnet test tests/Engines.Images.Tests --filter MatrixDoc -e UPDATE_MATRIX_DOC=1` |
| Re-record the performance baseline (owner's PC only) | `$env:RECORD_PERF_BASELINE=1; dotnet test tests/Integration.Tests --filter Twelve_megapixel` |
| Run the app from source | `dotnet run --project src/App -c Release` |
| Self-contained packages | `./scripts/publish.ps1` (or `-Rid win-x64`) |
| Check an installed copy from its folder | `(Start-Process .\WheelConvt.exe -ArgumentList '--self-test' -Wait -PassThru).ExitCode` (0 = pass) |

Publishing checks both package folders and runs the self-test for the host architecture.
Run the other build on matching hardware. The self-test starts the packaged worker without
installing hooks or opening the tray. It converts an in-memory PNG to JPEG and PDF and
checks that Resize changes the 1×1 sample into a 2×3 PNG. A failed check returns 1.
The result goes to the local log. See [manual checks](PHASE2_MANUAL_CHECKS.md) for the wheels.

`check.ps1` builds into `artifacts/check`, so a running copy of the app can't lock its files. The
UI tests (FlaUI) need an interactive desktop; they open small test windows for a minute but never
send real keystrokes to other apps.

## Where things live on a user's PC

| What | Where |
|---|---|
| Settings | `%APPDATA%\WheelConvt\settings.json` (a broken file is renamed `.broken` and defaults are used) |
| Recent custom tool values | `%LOCALAPPDATA%\WheelConvt\recent-tools.json` (numbers only) |
| Log (no file names unless debug logging is on) | `%LOCALAPPDATA%\WheelConvt\logs\wheelconvt.log` (rotates at 1 MB) |
| Sandbox profile (AppContainer "WheelConvt.Worker") | `%LOCALAPPDATA%\Packages\wheelconvt.worker\` (its `AC\Temp` holds decoder temp files) |
| Start with Windows | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` value `WheelConvt` |

The app grants the sandbox read/execute on its own install folder at start-up (no admin needed for
a per-user folder). An uninstaller (Phase 7) must remove the Run value and the AppContainer profile
(`DeleteAppContainerProfile("WheelConvt.Worker")`).

## Debugging the worker

The worker never logs. For a developer run outside the sandbox, set `WHEELCONVT_WORKER_DEBUG=1` and
start `WheelConvt.Worker.exe` by hand: on failure it prints exception types and stack traces (never
messages or paths) to stderr. The sandbox launcher never passes this variable.

## Known limitations (also in the app's "How to use")

- Drags from apps running as administrator don't open the wheel (Windows blocks the hook and the
  drop across integrity levels). Not worked around in v1.
- Pictures dragged straight from web pages and email attachments (virtual files) must be saved
  first.
- TIFF outputs carry no EXIF metadata (ImageMagick writes none into TIFF), even when "keep metadata"
  is on. Location can't leak through TIFF for the same reason (known issue K5, accepted).
- HEIC output is disabled pending a licensing decision; HEIC input ships via libde265 (HEVC patent
  risk recorded in CLAUDE.md).
