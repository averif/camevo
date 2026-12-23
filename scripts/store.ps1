#Requires -Version 7.2
# Builds individual MSIX uploads. No deployment, trust changes, credentials or submission.
[CmdletBinding(DefaultParameterSetName='Local')]
param(
    [Parameter(Mandatory)][string]$SdkBin,
    [Parameter(ParameterSetName='Local')][switch]$TestSign,
    [Parameter(ParameterSetName='Partner',Mandatory)][ValidatePattern('^[a-zA-Z0-9.-]{3,50}$')][string]$IdentityName,
    [Parameter(ParameterSetName='Partner',Mandatory)][ValidatePattern('^CN=.+')][string]$Publisher,
    [Parameter(ParameterSetName='Partner',Mandatory)][ValidateNotNullOrEmpty()][string]$PublisherDisplayName,
    [ValidatePattern('^[1-9]\d*\.\d+\.\d+\.0$')][string]$Version = '1.0.0.0'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$SdkBin = (Resolve-Path -LiteralPath $SdkBin).Path
function Get-SdkTool([string]$name) {
    $file = Join-Path $SdkBin $name
    $signature = Get-AuthenticodeSignature -LiteralPath $file
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation,') {
        throw "Expected a signed Microsoft SDK tool at $file"
    }
    return $file
}
$makeappx = Get-SdkTool 'makeappx.exe'
if ($TestSign) { $signtool = Get-SdkTool 'signtool.exe' }
$partner = $PSCmdlet.ParameterSetName -eq 'Partner'
if ($partner -and ($IdentityName -eq 'WheelConvt.LocalTest' -or $Publisher -eq 'CN=WheelConvt Local Test')) {
    throw 'Use the exact identity and publisher from Partner Center.'
}
$run = [guid]::NewGuid().ToString('N')
$dir = Join-Path $root "artifacts/store/$run"
& "$PSScriptRoot/publish.ps1" -StoreRun $run
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
Add-Type -AssemblyName System.Drawing

function Write-Logo([string]$file, [int]$size) {
    $bitmap = [Drawing.Bitmap]::new($size, $size)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $pen = [Drawing.Pen]::new([Drawing.Color]::FromArgb(43,140,126), 5)
    $dot = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(28,38,51))
    try {
        $g.SmoothingMode = 'AntiAlias'
        $g.ScaleTransform($size/32, $size/32)
        foreach ($i in 0..5) { $g.DrawArc($pen,4,4,24,24,(60*$i+5),50) }
        $g.FillEllipse($dot,12,12,8,8)
        $bitmap.Save($file,[Drawing.Imaging.ImageFormat]::Png)
    } finally { $dot.Dispose(); $pen.Dispose(); $g.Dispose(); $bitmap.Dispose() }
}

function Test-LocalSignature([string]$file) {
    # Generate a disposable, untrusted code signing identity only for this test file.
    $key = [Security.Cryptography.RSA]::Create(2048)
    $pfx = Join-Path $dir (([guid]::NewGuid()).ToString('N') + '.pfx')
    $password = [guid]::NewGuid().ToString('N')
    try {
        $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=WheelConvt Local Test',
            $key, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $oids = [Security.Cryptography.OidCollection]::new()
        [void]$oids.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.3'))
        $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($oids,$true))
        $now = [DateTimeOffset]::UtcNow
        $cert = $request.CreateSelfSigned($now.AddMinutes(-5),$now.AddDays(1))
        [IO.File]::WriteAllBytes($pfx,$cert.Export('Pfx',$password))
        & $signtool sign /fd SHA256 /f $pfx /p $password $file
        if ($LASTEXITCODE -ne 0) { throw 'Test signing failed.' }
        $signed = Get-AuthenticodeSignature -LiteralPath $file
        if ($signed.SignerCertificate.Thumbprint -ne $cert.Thumbprint -or $signed.Status -eq 'HashMismatch') {
            throw "Unexpected signature on $file"
        }
        Write-Host "Local signer matched ($($signed.Status)). No certificate installed."
    } finally {
        if (Test-Path -LiteralPath $pfx) { Remove-Item -LiteralPath $pfx }
        if ($cert) { $cert.Dispose() }
        $key.Dispose()
    }
}

foreach ($arch in 'x64','arm64') {
    $layout = Join-Path $dir "win-$arch"
    $assets = New-Item -ItemType Directory -Path "$layout/Assets"
    Write-Logo "$assets/StoreLogo.png" 50
    Write-Logo "$assets/Tile.png" 150
    Write-Logo "$assets/Icon.png" 44
    [xml]$xml = Get-Content -LiteralPath "$PSScriptRoot/StoreManifest.xml" -Raw
    $id = $xml.Package.Identity
    $id.ProcessorArchitecture = $arch
    $id.Version = $Version
    if ($partner) {
        $id.Name = $IdentityName
        $id.Publisher = $Publisher
        $xml.Package.Properties.PublisherDisplayName = $PublisherDisplayName
        if (Select-String -Path "$layout/legal/*.html" -SimpleMatch 'Draft for review') {
            throw 'Finalize the reviewed legal pages before preparing Partner Center uploads.'
        }
    }
    $xml.Save("$layout/AppxManifest.xml")
    $file = "$dir/$($id.Name)_$($Version)_$arch.msix"
    & $makeappx pack /d $layout /p $file /h SHA256 /no 2>&1 | Select-Object -Last 6 | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "MSIX validation failed for $arch" }
    if ($TestSign) { Test-LocalSignature $file }
    $zip = [IO.Compression.ZipFile]::OpenRead($file)
    try {
        foreach ($entry in 'AppxManifest.xml','AppxBlockMap.xml','WheelConvt.exe','WheelConvt.Worker.exe',
            'legal/privacy.html','legal/terms.html','legal/refunds.html','legal/legal.css','licenses/THIRD_PARTY_LICENSES.md') {
            if (!$zip.GetEntry($entry)) { throw "Missing $entry" }
        }
        if ([bool]$zip.GetEntry('AppxSignature.p7x') -ne $TestSign.IsPresent) { throw 'Unexpected signature state.' }
    } finally { $zip.Dispose() }
    & "$PSScriptRoot/verify-msix.ps1" -Path $file
    Get-FileHash -LiteralPath $file -Algorithm SHA256 | Format-List
}
