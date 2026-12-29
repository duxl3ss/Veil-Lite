# Build-time only. Wintun 0.14.1 from https://www.wintun.net/ (DLL hash taken from the verified archive)
[CmdletBinding()]
param([switch]$Offline)
$ErrorActionPreference = 'Stop'
$out = Join-Path (Split-Path -Parent $PSScriptRoot) 'bin-tools'
[void][System.IO.Directory]::CreateDirectory($out)
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Get-VerifiedVeilFile([string]$Uri, [string]$Name, [string]$Hash) {
    $target = Join-Path $out $Name
    if ((Test-Path -LiteralPath $target) -and (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -eq $Hash) {
        return $target
    }
    if ($Offline) { throw "Missing or invalid $Name in offline mode" }
    $tmp = Join-Path $out ([Guid]::NewGuid().ToString('N') + '.download')
    Invoke-WebRequest -UseBasicParsing -Uri $Uri -OutFile $tmp
    if ((Get-FileHash -LiteralPath $tmp -Algorithm SHA256).Hash -ne $Hash) { throw "Invalid SHA-256 for $Name" }
    Move-Item -LiteralPath $tmp -Destination $target -Force
    return $target
}

$zip = Get-VerifiedVeilFile 'https://www.wintun.net/builds/wintun-0.14.1.zip' 'wintun-0.14.1.zip' '07C256185D6EE3652E09FA55C0B673E2624B565E02C4B9091C79CA7D2F24EF51'
$archive = [System.IO.Compression.ZipFile]::OpenRead($zip)
try {
    foreach ($entry in @{'wintun/bin/amd64/wintun.dll'='wintun.dll'; 'wintun/LICENSE.txt'='Wintun-LICENSE.txt'}.GetEnumerator()) {
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry($entry.Key), (Join-Path $out $entry.Value), $true)
    }
} finally {
    $archive.Dispose()
}
if ((Get-FileHash -LiteralPath (Join-Path $out "wintun.dll") -Algorithm SHA256).Hash -ne "E5DA8447DC2C320EDC0FC52FA01885C103DE8C118481F683643CACC3220DAFCE") { throw "Invalid Wintun DLL" }
Write-Output "Verified Wintun 0.14.1 for Windows x64 in $out"
