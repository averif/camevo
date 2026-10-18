# WheelConvt (working title)

An offline drag-and-drop file converter for Windows. See [SPEC.md](SPEC.md) for what we're building
and [CLAUDE.md](CLAUDE.md) for how we work.

**Status:** Phase 0, the interaction spike. Nothing converts files yet.

## Build and check

Requires the .NET 8 SDK on Windows.

```powershell
./scripts/check.ps1                       # build, format check, tests, license check
dotnet run --project spike/Spike.App -c Release   # run the Phase 0 spike
```

Manual test plan for the spike: [docs/PHASE0_TEST_CHECKLIST.md](docs/PHASE0_TEST_CHECKLIST.md).

## Layout

```
spike/Spike.Logic   pure drag/tap/wheel logic (net8.0, unit-tested)
spike/Spike.App     throwaway WPF spike: low-level hooks, overlay, OLE drop (net8.0-windows)
tests/              xUnit tests
docs/               licenses, test checklists
scripts/check.ps1   must pass before every commit
```
