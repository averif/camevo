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

Step 'restore' { dotnet restore WheelConvt.sln }
Step 'build' { dotnet build WheelConvt.sln --no-restore -c Release }
Step 'format' { dotnet format WheelConvt.sln --verify-no-changes --no-restore }
Step 'test' { dotnet test WheelConvt.sln --no-build -c Release }

# License check: every NuGet package (incl. transitive) of a shipped project must be listed
# in docs/THIRD_PARTY_LICENSES.md. Test projects are not shipped and are skipped.
Write-Host '==> license check' -ForegroundColor Cyan
$licenses = Get-Content -Raw (Join-Path $root 'docs/THIRD_PARTY_LICENSES.md')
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
                if ($licenses -notmatch [regex]::Escape("``$($pkg.id)``")) {
                    $missing += "$($pkg.id) (in $($proj.Name))"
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
