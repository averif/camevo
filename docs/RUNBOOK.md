# Runbook

## Microsoft Store builds

Use PowerShell 7.2+ on Windows x64 with the Windows SDK x64 packaging tools.
Run from the repository root. Set $sdk to the directory containing MakeAppx.exe
and SignTool.exe. The local verification used SDK BuildTools 10.0.26100.9457.

~~~powershell
$sdk = 'artifacts/sdk9457'
./scripts/store.ps1 -SdkBin $sdk -TestSign
~~~

Omit -TestSign for unsigned local packages. Local runs generate fresh layouts,
logos and two packages in artifacts/store under a unique run ID. Allow at least
1 GB free in addition to the SDK and build caches. The test certificates are
short-lived, self-signed and never added to a trust store. The script deletes
its temporary PFX files. Do not distribute these packages. The loose app in
a Store layout requires package identity for ordinary startup. Use the regular
publish script with -LocalCheck for a runnable unpackaged preview.

To recheck each package run `./scripts/verify-msix.ps1 -Path <msix-file>`.
This compares payload blocks against the embedded SHA-256 map. It does not
establish publisher trust. See [Store submission](STORE_SUBMISSION.md) before
making a release candidate.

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
checks that Resize changes the 1×1 sample into a 2×3 PNG. It also converts SRT to WebVTT. A failed check returns 1.
The result goes to the local log. See [manual checks](PHASE2_MANUAL_CHECKS.md) for the wheels.

`check.ps1` builds into `artifacts/check`, so a running copy of the app can't lock its files. The
UI tests (FlaUI) need an interactive desktop; they open small test windows for a minute but never
send real keystrokes to other apps.

## Phase 6 Windows file actions

See the [user guide and manual checks](PHASE6_REPORT.md). The Windows build
uses the SDK projection for Windows 10 version 1809 or later. Use the published
folder or `dotnet run --project src/App -c Release`. Existing app output in
the older net10.0-windows folder predates the actions wheel.

## Phase 5 PDF and slides

Use the [Phase 5 checklist](PHASE5_REPORT.md). The packaged self-test also
extracts text from a generated spreadsheet PDF and converts PDF to PPTX and
back. No Office installation is required. The standard package script checks
for PDFium, PdfPig and OpenMcdf and excludes the test-only Open XML validator.

## Phase 4 file conversions

See [formats, limits and manual checks](PHASE4_REPORT.md). Use
`./scripts/publish.ps1 -LocalCheck` for fresh standard builds in
`artifacts/phase4-check` without replacing existing packages.

## Phase 3 private preview (Windows x64 only)

Use the pinned ZIP from the next section. The preview does not need a separate
tools directory, a PATH entry or WHEELCONVT_AUDIO_DIR. From the repo root in CMD run

```cmd
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/publish.ps1 -MediaPreview
```

Use the folder printed on the final OK line under `artifacts/phase3-preview`.
Quit any running tray copy and launch WheelConvt.exe from there. Keep the whole
folder together. Each build uses a new folder outside the standard CI upload.
Only use a build that passed the self-test. Do not distribute the preview.

The preview checks the pinned archive, extracts only the two tools and the LGPL
text, and copies [the local notice](FFMPEG_PREVIEW.md). On startup the app uses
only its own `media` folder and verifies and locks both binaries. A missing,
modified or unexpected file disables media without disabling image conversions.
An installed FFmpeg or environment override cannot replace these binaries.

Run `WheelConvt.exe --self-test --require-media` from the preview folder to
repeat the checks. This runs the image checks and converts synthetic WAV to
FLAC and GIF to H.264 MP4, then probes the outputs. Exit code 0 means success.
The standard build fails a required media check. Test playback, Explorer drag,
hotkey and Undo using the steps below. No preview is available for ARM64.

## Phase 3 local media tests (Windows x64 only)

The probe and encoder run in separate AppContainers. Both profiles receive read and
execute access to the directory below. Keep only the two verified tools there.
The app and publishing script never download FFmpeg. Only the explicit
private preview uses the local ZIP. For that build the ZIP alone is enough,
so skip the extraction step if you do not need the development tools.

```powershell
$probeUrl = 'https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/autobuild-2026-12-12-12-49/ffmpeg-n8.1.4-18-g22b33bc196-win64-lgpl-8.1.zip'
$probeHash = '8b43d6bc05e0a33522d25bcb85c8ac850a4d488e129160f4db833c260fe99066'
$probeFolder = 'artifacts/phase3-probe'
New-Item -ItemType Directory -Path $probeFolder -ErrorAction Stop
curl.exe --fail --location $probeUrl --output artifacts/ffprobe-lgpl.zip
if ($LASTEXITCODE -ne 0 -or (Get-FileHash artifacts/ffprobe-lgpl.zip).Hash -ne $probeHash) {
    throw 'Download failed or archive checksum mismatch'
}
tar.exe -xf artifacts/ffprobe-lgpl.zip -C $probeFolder --strip-components 2 ffmpeg-n8.1.4-18-g22b33bc196-win64-lgpl-8.1/bin/ffprobe.exe ffmpeg-n8.1.4-18-g22b33bc196-win64-lgpl-8.1/bin/ffmpeg.exe
if ($LASTEXITCODE -ne 0) { throw 'Media tool extraction failed' }
```

Run `./scripts/check.ps1` or use the focused command below. The tests verify
each executable by SHA-256. With only ffprobe installed, audio and video engine tests skip. Without
ffprobe, all real media tests skip. Parser and process-failure tests always run.

```powershell
$probePath = (Resolve-Path 'artifacts/phase3-probe').Path
dotnet test tests/Native.Tests -c Release --filter 'FullyQualifiedName~MediaProbeTests|FullyQualifiedName~AudioEngineTests|FullyQualifiedName~VideoEngineTests|FullyQualifiedName~VideoToolTests|FullyQualifiedName~VideoMergeTests|FullyQualifiedName~MediaValidationTests|FullyQualifiedName~MediaTimingTests|FullyQualifiedName~AudioToolTests' -e "WHEELCONVT_PROBE_DIR=$probePath"
```

For local use, pass the absolute tools directory and an allowance gate to
`SandboxedAudioConverter`. Call `ConvertFileAsync(path, target, progress, cancellationToken)`
to save beside the input. A collision adds a numbered suffix. Only files below 2 GiB
can be committed as outputs. The 8 MiB prefix limit applies only to the in-memory
probe overload. For seekable inspection, pass a stream from `SourceFile.OpenRead`.

### Local video engine

Use the verified directory above and keep the runtime open for the whole conversion.
For example, in a local Windows x64 test with a reference to Native, use the following
code with an absolute `directory`, a source `path` and a cancellation token.

```csharp
using var tools = LocalAudioTools.Open(directory);
var video = tools.CreateVideoConverter(AlwaysAllowGate.Instance);
var output = await video.ConvertFileAsync(path, VideoFormat.WebM,
    new Progress<ConversionProgress>(), cancellationToken);
```

The [matrix](CONVERSION_MATRIX.md) lists the available pairs. The engine selects
the first video track excluding cover art and the first audio track if present.
GIF drops audio. Other formats pad odd dimensions to even sizes. The same output
size and collision rules apply as for audio. The existing audio opt-in enables video too.

### Try the local audio and video wheel

Exit any running copy from the tray first. From the repository root in PowerShell,
after preparing the two tools above, launch the app in a session with the opt-in set.

```powershell
$env:WHEELCONVT_AUDIO_DIR = (Resolve-Path 'artifacts/phase3-probe').Path
dotnet run --project src/App -c Release
```

In Command Prompt (CMD), use these commands from the repository root instead.

```cmd
set "WHEELCONVT_AUDIO_DIR=%CD%\artifacts\phase3-probe"
dotnet run --project src/App -c Release
```

The app checks both SHA-256 hashes before opening the wheel and keeps the tools
locked against writes. The directory must contain only those two executables.
If setup fails, the app logs that media is disabled and keeps the image wheel.
To disable media conversions, quit the app and clear the variable in that shell
with `$env:WHEELCONVT_AUDIO_DIR = $null` in PowerShell or `set "WHEELCONVT_AUDIO_DIR="`
in CMD before launching again.

Manual checks on Windows x64

1. Start dragging a WAV and tap the conversion key. Check six choices, including
   MP3 and excluding WAV. Drop on MP3 and play the result. Verify Undo removes
   only that output and preserves the original.
2. Select an MP4 with sound in Explorer and use the configured selection shortcut.
   Expect MP3, MOV, MKV, WEBM and GIF. Use Right and Enter to extract MP3.
   Repeat with Esc and check that no file appears.
3. Drag a silent MP4 and check the same video targets without MP3. Drop on MOV,
   play the result and verify Undo. Try a GIF and check that it offers MP4, MOV,
   MKV and WEBM. GIF output is always silent.
4. Select a silent clip and one with sound. Choose MP3 and check that only the
   audible file converts and the summary reports one skip for no audio track.
   An image and a movie together should report no shared format.
5. Use a chosen output folder and cancel a long batch. Confirm completed files
   remain usable, unfinished files disappear and the wheel reopens normally.

### Try the audio tools

With the same local launch, drag audio in Explorer and tap the File tools key
(Ctrl by default). Drop on a tool for its first preset or move outward to choose.

1. Trim a recording longer than a minute. Check that the FLAC starts at the
   beginning and ends after 15, 30 or 60 seconds. Shorter tracks end naturally.
2. Compress a WAV to MP3 at 128, 96 or 64 kbps. Try 128 on the 64 kbps result.
   A copy as large as the original or larger should be skipped.
3. Normalize a quiet track and compare playback at the same player volume.
   The single-pass loudness targets are −16, −14 and −23 LUFS. The resulting
   48 kHz FLAC may differ from the target, especially for very short recordings.
4. Drag 2–16 tracks. Choose Merge, reorder with Ctrl+Up or Ctrl+Down and confirm.
   Listen across joins and check the first track determines the output name.
   Expect one 48 kHz stereo FLAC. Undo should recycle only that output.
5. Cancel the order dialog and separately cancel a long encode. Verify the
   originals are intact and no partial output remains.

### Try the video tools

Use the same opt-in launch above. During a drag, tap the configured File tools
key (Ctrl by default). The inner ring applies the first preset. Move outward to
choose another, or use the arrow keys and Enter. Esc cancels.

1. Use a clip with sound longer than 15 seconds. Trim to the first 15 seconds and
   play the MP4. Check playback sync and verify the source is unchanged.
2. Try centered square Crop, 50% Resize and Mute. Confirm the first two keep
   sound. Mute should disappear on a silent clip and skip silent clips in a batch.
3. Choose Frame at 1 second and inspect the PNG. Request 5 seconds on a shorter
   clip and confirm that no incomplete file appears.
4. Compress a large clip. A saved file must be smaller. Try Undo and confirm the
   source remains. Verify the chosen output folder, cancellation and name collisions.

All edits re-encode the first video stream and keep at most the first audio stream.
Compress limits the long edge to 1280 or 854 pixels. Trim keeps the beginning of
the clip. Frame exports one still. See the [preset list](CONVERSION_MATRIX.md).

### Merge videos

1. Select 2–16 clips with the local media tools enabled. Drag them and tap Ctrl
   (or your configured File tools key). Drop on Merge. The dialog starts in
   natural filename order. Reorder with the buttons or Ctrl+Up and Ctrl+Down.
2. Confirm to create one MP4. The first clip sets the basename and default
   folder. A chosen output folder overrides that location. For example,
   `clip 1.mov` produces `clip 1 (merged).mp4`. Existing files are preserved.
3. Check playback in the selected order. The first clip sets the canvas up to
   1920 pixels on its long edge. Other shapes receive padding. Video is 30 fps.
   Clips without audio should be quiet and an entirely silent selection should
   have no audio stream. Check sync across joins and verify Undo targets one file.
4. Cancel the ordering dialog, then try cancelling during encoding. Confirm
   neither operation leaves a partial file. A missing or unreadable selected
   clip should fail the merge without affecting any source.
5. Start with a portrait phone MOV that uses a 90-degree display rotation.
   Follow it with a landscape video. Verify the merged MP4 is portrait, the
   first clip is upright and the second is padded. Reverse the order and check
   that both clips stay upright on a landscape canvas. Listen for sync at the
   join and check the original files are unchanged.

MediaTimingTests cover a one-second 4K SDR clip and generated flashes and tones
with different audio and video start times. For a real-world check, record two
phone clips with a visible hand clap near each end. Convert and merge them.
Compare each clap to the original, especially after the join. Check HDR color
and long recordings separately. A job can still reach
the 2 GiB output cap, five CPU minutes or ten minutes of elapsed time.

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
