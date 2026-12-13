# Builds self-contained, no-install folders for Windows (no .NET needed on the target PC, no admin).
# Usage: ./scripts/publish.ps1                 # win-x64 and win-arm64
#        ./scripts/publish.ps1 -Rid win-x64
# Output: artifacts/publish/<rid>/  (run WheelConvt.exe; WheelConvt.exe --self-test checks the sandbox)
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string[]]$Rid = @('win-x64', 'win-arm64'),
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

foreach ($r in $Rid) {
    $out = Join-Path $root "artifacts/publish/$r"
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    Write-Host "==> publish $r" -ForegroundColor Cyan

    # App and worker go into the same folder; both self-contained for the same runtime identifier.
    foreach ($proj in 'src/App/App.csproj', 'src/Worker/Worker.csproj') {
        dotnet publish $proj -c $Configuration -r $r --self-contained true -o $out -p:PublishReadyToRun=false -p:DebugType=none
        if ($LASTEXITCODE -ne 0) { Write-Host "FAILED: publish $proj ($r)" -ForegroundColor Red; exit 1 }
    }

    # License notices ship with the app (LGPL and others require the texts; see THIRD_PARTY_LICENSES.md).
    $licenses = Join-Path $out 'licenses'
    New-Item -ItemType Directory -Force $licenses | Out-Null
    Copy-Item (Join-Path $root 'docs/THIRD_PARTY_LICENSES.md') $licenses
    $magick = Get-ChildItem (Join-Path $env:USERPROFILE '.nuget/packages/magick.net-q16-anycpu') -Directory | Sort-Object Name | Select-Object -Last 1
    Copy-Item (Join-Path $magick.FullName 'Notice.txt') (Join-Path $licenses 'Magick.NET-Notice.txt')

    # Verify the folder: required files present, nothing test-only shipped.
    $required = 'WheelConvt.exe', 'WheelConvt.Worker.exe', 'WheelConvt.Engines.Images.dll', 'Magick.NET-Q16-AnyCPU.dll', 'PdfSharp.dll'
    foreach ($f in $required) {
        if (-not (Test-Path (Join-Path $out $f))) { Write-Host "FAILED: $f missing in $r" -ForegroundColor Red; exit 1 }
    }

    $architecture = $r.Substring(4)
    $native = Get-Item -LiteralPath (Join-Path $out "Magick.Native-Q16-$architecture.dll")

    $forbidden = Get-ChildItem $out -Recurse -File | Where-Object { $_.Name -match '^(NetVips|libvips|UglyToad|PdfPig|FlaUI|xunit|Microsoft\.TestPlatform|testhost)' }
    if ($forbidden) {
        Write-Host "FAILED: test-only files in the $r package:" -ForegroundColor Red
        $forbidden | ForEach-Object { Write-Host "  $($_.Name)" -ForegroundColor Red }
        exit 1
    }

    # Exercise the published executable and its own worker on matching hardware.
    if ($architecture -eq [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()) {
        $app = Join-Path $out 'WheelConvt.exe'
        $test = Start-Process -FilePath $app -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
        if ($test.ExitCode -ne 0) { throw "FAILED: $r self-test (exit $($test.ExitCode))" }
        Write-Host "PASS: $r self-test (JPEG, PDF, Resize)" -ForegroundColor Green
    }
    else {
        Write-Host "SKIPPED: run WheelConvt.exe --self-test on $architecture hardware" -ForegroundColor Yellow
    }

    $size = [math]::Round(((Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum) / 1MB)
    Write-Host "OK: $out ($size MB; native: $($native.Name -join ', '))" -ForegroundColor Green
}
