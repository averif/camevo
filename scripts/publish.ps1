# Builds self-contained, no-install folders for Windows (no .NET needed on the target PC, no admin).
# Usage: ./scripts/publish.ps1                 # win-x64 and win-arm64
#        ./scripts/publish.ps1 -Rid win-x64
#        ./scripts/publish.ps1 -MediaPreview   # local x64 only, outside artifacts/publish
#        ./scripts/publish.ps1 -LocalCheck     # new standard packages without replacing prior builds
# Output: artifacts/publish/<rid>/  (run WheelConvt.exe; WheelConvt.exe --self-test checks the sandbox)
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string[]]$Rid = @('win-x64', 'win-arm64'),
    [string]$Configuration = 'Release',
    [ValidatePattern('^[0-9a-f]{32}$')]
    [string]$StoreRun,
    [switch]$LocalCheck,
    [switch]$MediaPreview
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

if ($StoreRun -and ($LocalCheck -or $MediaPreview)) { throw 'Store packaging requires an isolated standard build.' }
if ($MediaPreview) {
    if (-not $PSBoundParameters.ContainsKey('Rid')) { $Rid = @('win-x64') }
    if ($Rid.Count -ne 1 -or $Rid[0] -ne 'win-x64' -or [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString() -ne 'X64') {
        throw 'The local media preview requires a Windows x64 host and win-x64 target.'
    }
}

function Add-PreviewMedia([string]$outputFolder, [string]$licenseFolder) {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.File]::OpenRead((Join-Path $root 'artifacts/ffprobe-lgpl.zip'))
    try {
        $hash = (Get-FileHash -InputStream $archive -Algorithm SHA256).Hash
        if ($hash -ne '8B43D6BC05E0A33522D25BCB85C8AC850A4D488E129160F4DB833C260FE99066') {
            throw 'Unexpected FFmpeg archive checksum. See docs/RUNBOOK.md.'
        }
        $archive.Position = 0
        $zip = [IO.Compression.ZipArchive]::new($archive, [IO.Compression.ZipArchiveMode]::Read)
        try {
            $prefix = 'ffmpeg-n8.1.4-18-g22b33bc196-win64-lgpl-8.1'
            $media = Join-Path $outputFolder 'media'
            New-Item -ItemType Directory -Path $media | Out-Null
            foreach ($name in 'ffprobe.exe', 'ffmpeg.exe') {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry("$prefix/bin/$name"), (Join-Path $media $name))
            }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry("$prefix/LICENSE.txt"), (Join-Path $licenseFolder 'FFmpeg-LGPL-3.0.txt'))
        } finally { $zip.Dispose() }
    } finally { $archive.Dispose() }
    Copy-Item -LiteralPath (Join-Path $root 'docs/FFMPEG_PREVIEW.md') -Destination $licenseFolder
}

foreach ($r in $Rid) {
    if ($StoreRun) {
        $out = Join-Path $root "artifacts/store/$StoreRun/$r"
        New-Item -ItemType Directory -Path $out | Out-Null
    }
    elseif ($MediaPreview) {
        # Never put media binaries in the CI upload tree. Keep previous previews untouched.
        $out = Join-Path $root ("artifacts/phase3-preview/" + (Get-Date -Format 'yyyyMMdd-HHmmss') + "-$r")
        New-Item -ItemType Directory -Path $out | Out-Null
    }
    elseif ($LocalCheck) {
        $out = Join-Path $root ("artifacts/phase4-check/" + (Get-Date -Format 'yyyyMMdd-HHmmss') + "-$r")
        New-Item -ItemType Directory -Path $out | Out-Null
    }
    else {
        $out = Join-Path $root "artifacts/publish/$r"
        if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    }
    Write-Host "==> publish $r" -ForegroundColor Cyan

    # App and worker go into the same folder; both self-contained for the same runtime identifier.
    foreach ($proj in 'src/App/App.csproj', 'src/Worker/Worker.csproj') {
        dotnet publish $proj -c $Configuration -r $r --self-contained true -o $out -p:PublishReadyToRun=false -p:DebugType=none "-p:MediaPreview=$($MediaPreview.IsPresent)" "-p:StoreBuild=$([bool]$StoreRun)"
        if ($LASTEXITCODE -ne 0) { Write-Host "FAILED: publish $proj ($r)" -ForegroundColor Red; exit 1 }
    }

    # License notices ship with the app (LGPL and others require the texts; see THIRD_PARTY_LICENSES.md).
    $licenses = Join-Path $out 'licenses'
    New-Item -ItemType Directory -Force $licenses | Out-Null
    Copy-Item (Join-Path $root 'docs/THIRD_PARTY_LICENSES.md') $licenses
    foreach ($notice in 'SharpCompress', 'ExcelDataReader', 'RtfPipe', 'HtmlAgilityPack', 'Markdig') {
        Copy-Item -LiteralPath (Join-Path $root "docs/licenses/$notice.txt") -Destination $licenses
        if (-not (Test-Path -LiteralPath (Join-Path $out "$notice.dll"))) { throw "Missing worker library $notice" }
    }
    foreach ($file in 'PdfPig-LICENSE.txt','PdfPig-NOTICES.txt','OpenMcdf.txt') {
        Copy-Item -LiteralPath (Join-Path $root "docs/licenses/$file") -Destination $licenses
    }
    Expand-Archive -LiteralPath (Join-Path $root 'docs/licenses/PDFium.zip') -DestinationPath (Join-Path $licenses 'PDFium')
    $magick = Get-ChildItem (Join-Path $env:USERPROFILE '.nuget/packages/magick.net-q16-anycpu') -Directory | Sort-Object Name | Select-Object -Last 1
    Copy-Item (Join-Path $magick.FullName 'Notice.txt') (Join-Path $licenses 'Magick.NET-Notice.txt')

    if ($MediaPreview) {
        Add-PreviewMedia $out $licenses
    }
    elseif (Get-ChildItem -LiteralPath $out -File -Recurse | Where-Object { $_.Name -in 'ffmpeg.exe', 'ffprobe.exe' }) {
        throw 'Media tools found in a standard package.'
    }

    # Verify the folder: required files present, nothing test-only shipped.
    $required = 'Microsoft.Windows.SDK.NET.dll', 'WinRT.Runtime.dll', 'WheelConvt.exe', 'WheelConvt.Worker.exe', 'WheelConvt.Engines.Images.dll', 'Magick.NET-Q16-AnyCPU.dll', 'PdfSharp.dll', 'UglyToad.PdfPig.dll', 'UglyToad.PdfPig.DocumentLayoutAnalysis.dll', 'OpenMcdf.dll', 'pdfium.dll'
    foreach ($f in $required) {
        if (-not (Test-Path (Join-Path $out $f))) { Write-Host "FAILED: $f missing in $r" -ForegroundColor Red; exit 1 }
    }

    $architecture = $r.Substring(4)
    $native = Get-Item -LiteralPath (Join-Path $out "Magick.Native-Q16-$architecture.dll")

    $forbidden = Get-ChildItem $out -Recurse -File | Where-Object { $_.Name -match '^(NetVips|libvips|DocumentFormat.OpenXml|FlaUI|xunit|Microsoft\.TestPlatform|testhost)' }
    if ($forbidden) {
        Write-Host "FAILED: test-only files in the $r package:" -ForegroundColor Red
        $forbidden | ForEach-Object { Write-Host "  $($_.Name)" -ForegroundColor Red }
        exit 1
    }

    # Exercise the published executable and its own worker on matching hardware.
    if ($architecture -eq [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()) {
        $app = Join-Path $out 'WheelConvt.exe'
        $testArgs = if ($MediaPreview) { '--self-test --require-media' } else { '--self-test' }
        $test = Start-Process -FilePath $app -ArgumentList $testArgs -WindowStyle Hidden -Wait -PassThru
        if ($test.ExitCode -ne 0) { throw "FAILED: $r self-test (exit $($test.ExitCode))" }
        if ($MediaPreview) { Write-Host "PASS: verified local FFmpeg, WAV to FLAC, GIF to MP4" -ForegroundColor Green }
        Write-Host "PASS: $r self-test (JPEG, PDF, Resize, SRT to WebVTT, PDF text and PPTX round trip)" -ForegroundColor Green
    }
    else {
        Write-Host "SKIPPED: run WheelConvt.exe --self-test on $architecture hardware" -ForegroundColor Yellow
    }

    $size = [math]::Round(((Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum) / 1MB)
    Write-Host "OK: $out ($size MB; native: $($native.Name -join ', '))" -ForegroundColor Green
}
