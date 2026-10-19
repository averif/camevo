# WheelConvt (working title)

An offline drag-and-drop file converter for Windows. Drag files, tap Shift, and drop them on a
format in the wheel. See [SPEC.md](SPEC.md) for what we're building and [CLAUDE.md](CLAUDE.md) for
how we work.

**Status:** Phase 1 (image converter) is built and waiting for the owner's manual test pass.
Phase reports: [Phase 0](docs/PHASE0_REPORT.md), [Phase 1 plan](docs/PHASE1_PLAN.md),
[Phase 1 report](docs/PHASE1_REPORT.md).

## Build, test, run

Requires Windows and the .NET 10 SDK.

```powershell
./scripts/check.ps1                              # build, format check, all tests, license check (must pass before a commit)
dotnet run --project src/App -c Release           # run the app from source (tray icon appears)
./scripts/publish.ps1                             # self-contained folders: artifacts/publish/win-x64 and win-arm64
```

A published folder runs on a PC without .NET and without admin rights. To check an install:
`WheelConvt.exe --self-test` (exit code 0 = the sandboxed converter works; result in the log).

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
