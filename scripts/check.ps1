# Runs everything that must pass before a commit: build, format check, tests, license check.
# Usage: ./scripts/check.ps1   (from the repo root or anywhere)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

function Step([string]$name, [scriptblock]$body) {
    Write-Host "==> $name" -ForegroundColor Cyan
    & $body
    if ($LASTEXITCODE -ne 0) {
        Write-Host "FAILED: $name" -ForegroundColor Red
        exit $LASTEXITCODE
    }
}

# Separate output folder so a running copy of the app (locked DLLs) never breaks the check.
$artifacts = Join-Path $root 'artifacts/check'

Step 'restore' { dotnet restore WheelConvt.sln }
Step 'build' { dotnet build WheelConvt.sln -c Release --artifacts-path $artifacts }
Step 'format' { dotnet format WheelConvt.sln --verify-no-changes --no-restore }
Step 'test' { dotnet test WheelConvt.sln --no-build -c Release --artifacts-path $artifacts --filter 'Category!=Performance&Category!=LocalFixtures' }

# Tests on local-only fixtures (license unknown, never committed; docs/LOCAL_FIXTURES.md).
# They run whenever the files are present; otherwise the skip is printed, never silent.
$localHeic = Get-ChildItem (Join-Path $root 'fixtures-local/heic') -Filter *.heic -ErrorAction SilentlyContinue
if ($localHeic) {
    Step 'local fixtures (HEIC)' { dotnet test tests/Engines.Images.Tests --no-build -c Release --artifacts-path $artifacts --filter 'Category=LocalFixtures' }
    Step 'local fixtures (HEIC, sandboxed worker)' { dotnet test tests/Integration.Tests --no-build -c Release --artifacts-path $artifacts --filter 'Category=LocalFixtures' }
}
else {
    Write-Host '==> local fixtures: SKIPPED (no files in fixtures-local/heic; see docs/LOCAL_FIXTURES.md)' -ForegroundColor Yellow
}

$probeDirectory = Join-Path $root 'artifacts/phase3-probe'
if (Test-Path -LiteralPath (Join-Path $probeDirectory 'ffprobe.exe') -PathType Leaf) {
    Step 'local media (sandboxed probe and optional audio and video engines)' {
        dotnet test tests/Native.Tests --no-build -c Release --artifacts-path $artifacts --filter 'Category=LocalFixtures' -e "WHEELCONVT_PROBE_DIR=$probeDirectory"
    }
}
else {
    Write-Host '==> local media: SKIPPED (see docs/RUNBOOK.md)'
}

# Timing tests run alone afterwards: in the parallel run above they compete for CPU with the
# sandbox and UI tests and measure contention instead of the conversion.
Step 'performance' { dotnet test tests/Integration.Tests --no-build -c Release --artifacts-path $artifacts --filter 'Category=Performance' }

# License check: every NuGet package (incl. transitive) of a shipped project (src/, spike/) must be
# listed in the "Bundled" part of docs/THIRD_PARTY_LICENSES.md. Packages listed only in the
# "Build and test only" part are approved for test projects and must never reach a shipped project.
Write-Host '==> license check' -ForegroundColor Cyan
$licenseDoc = Get-Content -Raw (Join-Path $root 'docs/THIRD_PARTY_LICENSES.md')
$split = $licenseDoc -split '(?m)^## Build and test only', 2
$licenses = $split[0]
$testOnly = if ($split.Count -gt 1) { $split[1] } else { '' }
$shipped = Get-ChildItem -Recurse -Filter *.csproj -Path (Join-Path $root 'src'), (Join-Path $root 'spike') -ErrorAction SilentlyContinue
$missing = @()
foreach ($proj in $shipped) {
    $json = dotnet list $proj.FullName package --include-transitive --format json | Out-String | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0) { Write-Host "FAILED: dotnet list package for $($proj.Name)" -ForegroundColor Red; exit 1 }
    if ($json.problems) {
        $json.problems | ForEach-Object { Write-Host $_.text -ForegroundColor Red }
        exit 1
    }
    foreach ($p in $json.projects) {
        foreach ($fw in @($p.frameworks)) {
            if ($null -eq $fw) { continue }
            $all = @($fw.topLevelPackages) + @($fw.transitivePackages)
            foreach ($pkg in $all) {
                if ($null -eq $pkg) { continue }
                $token = [regex]::Escape("``$($pkg.id)``")
                if ($licenses -notmatch $token) {
                    if ($testOnly -match $token) {
                        $missing += "$($pkg.id) (in $($proj.Name)) is approved for TESTS ONLY and must not ship"
                    }
                    else {
                        $missing += "$($pkg.id) (in $($proj.Name))"
                    }
                }
            }
        }
    }
}
if ($missing.Count -gt 0) {
    Write-Host 'Bundled packages missing from docs/THIRD_PARTY_LICENSES.md:' -ForegroundColor Red
    $missing | Sort-Object -Unique | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
    exit 1
}

Write-Host 'All checks passed.' -ForegroundColor Green
