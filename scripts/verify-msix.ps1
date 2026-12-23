#Requires -Version 7.2
# Check uncompressed bytes independently of the signing certificate's trust chain.
param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = 'Stop'
$zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
try {
    $reader = [IO.StreamReader]::new($zip.GetEntry('AppxBlockMap.xml').Open())
    try { [xml]$map = $reader.ReadToEnd() } finally { $reader.Dispose() }
    if ($map.BlockMap.HashMethod -ne 'http://www.w3.org/2001/04/xmlenc#sha256') { throw 'Expected SHA256.' }
    $sha = [Security.Cryptography.SHA256]::Create()
    $buffer = [byte[]]::new(65536)
    try {
        foreach ($item in $map.BlockMap.File) {
            $name = $item.Name.Replace('\','/')
            $entry = $zip.GetEntry($name)
            if (!$entry -or $entry.Length -ne [long]$item.Size) { throw "Missing or truncated file $name" }
            $stream = $entry.Open()
            try {
                $remaining = $entry.Length
                foreach ($block in $item.SelectNodes("*[local-name()='Block']")) {
                    $count = [int][Math]::Min([long]65536,$remaining)
                    $read = 0
                    while ($read -lt $count) {
                        $n = $stream.Read($buffer,$read,$count-$read)
                        if (!$n) { throw "Unexpected end of $name" }
                        $read += $n
                    }
                    if ([Convert]::ToBase64String($sha.ComputeHash($buffer,0,$count)) -cne $block.Hash) {
                        throw "Block hash mismatch in $name"
                    }
                    $remaining -= $count
                }
                if ($remaining -ne 0) { throw "Incomplete block map for $name" }
            } finally { $stream.Dispose() }
        }
        Write-Host "Verified $($map.BlockMap.File.Count) files in $Path"
    } finally { $sha.Dispose() }
} finally { $zip.Dispose() }
