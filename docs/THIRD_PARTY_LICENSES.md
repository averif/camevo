# Third-party licenses

Every library bundled with the app must be listed here with its license. `scripts/check.ps1`
fails if a NuGet package used by a shipped project (anything under `src/` or `spike/`) is not
listed below by its package id in backticks.

Rule: no AGPL or GPL code is linked into the app (see CLAUDE.md rule 6).

## Bundled (shipped with the app)

| Package | Version | License | Notes |
|---|---|---|---|
| _none yet_ | | | Phase 0 spike uses only .NET 8 / WPF (MIT, part of the runtime). |

## Build and test only (not shipped)

| Package | License |
|---|---|
| `xunit`, `xunit.runner.visualstudio` | Apache-2.0 |
| `Microsoft.NET.Test.Sdk` | MIT |
