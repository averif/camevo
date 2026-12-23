# Camevo

[Logo and Windows icon assets](brand/README.md)

Previously known as WheelConvt. Existing builds and executable names retain WheelConvt for compatibility.

An offline drag-and-drop file converter for Windows. Drag files, tap Shift, and drop them on a
format in the wheel. See [SPEC.md](SPEC.md) for what we're building and [CLAUDE.md](CLAUDE.md) for
how we work.

**Phase 7** adds a separate Microsoft Store build with a free monthly
allowance, one-time Pro checkout, purchase restoration and Store updates.
Local previews stay unrestricted. [Release status and testing](docs/PHASE7_REPORT.md).
No Store release or live purchase is available yet.

**Phase 6** adds a third wheel. Drag files or folders and tap Alt for Share,
Float, Copy, Move, Copy Path or Terminal. The same actions are available with
the Explorer selection shortcut. [Read the file actions guide](docs/PHASE6_REPORT.md).

**Phase 5** adds PDF and PowerPoint exports plus six PDF tools. Drag PDFs and
tap Ctrl to split, merge, extract, rotate, compress or manage a copy's password.
See [PDF and slides](docs/PHASE5_REPORT.md) for supported content and limits.

**Phase 4** adds 70 conversions for documents, spreadsheets, archives and subtitles.
Use Ctrl during a drag for Create ZIP, Extract here or Shift timing. Read the
[format limits](docs/PHASE4_REPORT.md) before converting formatted files.
Audio and video require the [private x64 preview or verified local tools](docs/RUNBOOK.md).

The app also includes six image tools. Tap Ctrl during a drag to compress, resize, crop,
rotate or flip, strip metadata, or combine images into one PDF. Select files in Explorer
and press Ctrl+Alt+Space to open the wheel without dragging. If the default is taken,
Camevo tries Ctrl+Alt+Shift+Space and remembers it when available.

See the [supported formats and presets](docs/CONVERSION_MATRIX.md) and the reports for
[Phase 0](docs/PHASE0_REPORT.md), [Phase 1](docs/PHASE1_REPORT.md) and [Phase 2](docs/PHASE2_REPORT.md).

## Build, test, run

Build on Windows 10 version 1809 or later or Windows 11 with the .NET 10 SDK.

```powershell
./scripts/check.ps1                              # build, format check, all tests, license check (must pass before a commit)
dotnet run --project src/App -c Release           # run the app from source (tray icon appears)
./scripts/publish.ps1                             # self-contained folders: artifacts/publish/win-x64 and win-arm64
```

A published folder runs on a PC without .NET and without admin rights. To check an install:
`WheelConvt.exe --self-test` (exit code 0 means JPEG, PDF and Resize passed in the sandbox).

More in [docs/RUNBOOK.md](docs/RUNBOOK.md).

## Layout

```
src/Core            pure logic: formats, capability matrix, wheel model, pipeline, settings (net10.0)
src/Engines.Images  ImageMagick + PDFsharp converter, streams only (net10.0)
src/Worker          WheelConvt.Worker.exe: decodes untrusted images inside the sandbox (net10.0)
src/Native          Win32: hooks, OLE drop target, AppContainer + job object sandbox, safe output files
src/App             WheelConvt.exe: WPF tray app, wheel, notifications, settings
tests/              unit, engine, native, integration (real sandbox), FlaUI UI tests
spike/              Phase 0 interaction spike (throwaway, not shipped)
docs/               reports, plans, manual checklists, licenses, generated conversion matrix
```
