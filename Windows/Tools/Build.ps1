# Build a framework-dependent Windows x64 package. Never fetch a prebuilt proxy engine.
[CmdletBinding()]
param([switch]$Offline, [switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$priorJobs = $env:CARGO_BUILD_JOBS
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$windows = Split-Path -Parent $PSScriptRoot
$root = Split-Path -Parent $windows
$dotnet = (Get-Command dotnet.exe).Source
if (!( & $dotnet --list-sdks | Where-Object { $_ -match '^10\.' })) {
    $local = Join-Path $env:LOCALAPPDATA 'VeilTools\dotnet\dotnet.exe'
    if (!(Test-Path -LiteralPath $local)) { throw 'Install the .NET 10 SDK for Windows x64.' }
    $dotnet = $local
}

Push-Location -LiteralPath $root
try {
    $flags = @()
    if ($Offline) {
        $flags += '--offline'
        if (!(Test-Path -LiteralPath 'Windows/bin-tools/wintun-0.14.1.zip')) {
            throw 'The verified Wintun archive is required for an offline build.'
        }
    }
    & "$PSScriptRoot\Prepare-Wintun.ps1" -Offline:$Offline
    $triple = ((& rustc -vV) | Where-Object { $_ -like "host: *" }) -replace "^host: ", ""
    if ($triple -notin @("x86_64-pc-windows-gnu","x86_64-pc-windows-msvc")) { throw "Use a Windows x64 Rust host toolchain." }
    if (!$env:CARGO_BUILD_JOBS) { $env:CARGO_BUILD_JOBS = "6" }
    # Keep compiler panic locations useful without embedding a workstation account name.
    $priorFlags = $env:CARGO_ENCODED_RUSTFLAGS
    $rustOptions = @()
    if ($priorFlags) { $rustOptions += $priorFlags }
    elseif ($env:RUSTFLAGS) { $rustOptions += $env:RUSTFLAGS.Trim() -split "\s+" }
    $rustOptions += "--remap-path-prefix=$env:USERPROFILE=/user"
    if ($env:CARGO_HOME) { $rustOptions += "--remap-path-prefix=$env:CARGO_HOME=/cargo" }
    $rustOptions += "--remap-path-prefix=$root=/source"
    Push-Location -LiteralPath Core
    try {
        $env:CARGO_ENCODED_RUSTFLAGS = $rustOptions -join [char]31
        & cargo build --locked --release --target $triple --target-dir target -p rv-desktop --bin veil-core @flags
    } finally {
        $env:CARGO_ENCODED_RUSTFLAGS = $priorFlags
        Pop-Location
    }
    if ($LASTEXITCODE) { throw 'Core build failed.' }
    Copy-Item -LiteralPath "Core/target/$triple/release/veil-core.exe" -Destination Windows/bin-tools/veil-core.exe -Force

    $restore = @()
    if ($Offline) {
        $restore += @('--source', (Resolve-Path Windows/bin-tools).Path, '-p:NuGetAudit=false')
    }
    & $dotnet restore Windows/Tests/Veil.Tests.csproj @restore
    if ($LASTEXITCODE) { throw 'NuGet restore failed.' }
    if (!$SkipTests) {
        & $dotnet run --project Windows/Tests/Veil.Tests.csproj -c Release --no-restore
        if ($LASTEXITCODE) { throw 'Tests failed.' }
    }
    $output = Join-Path $windows 'artifacts\Veil-Lite-win-x64'
    if (Test-Path -LiteralPath $output) {
        # A fresh output directory prevents old builds from leaking into the archive.
        $output += '-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff')
    }
    & $dotnet publish Windows/Veil.csproj -c Release --no-restore --no-self-contained -o $output -p:DebugType=None
    if ($LASTEXITCODE) { throw 'Publish failed.' }
    foreach ($item in @('VeilLite.exe','Veil.Tunnel.exe','Veil.Tunnel.dll','veil-core.exe','wintun.dll','Wintun-LICENSE.txt',
                        'Licenses/LICENSE','Licenses/LICENSE-DESIGN.md','Licenses/THIRD_PARTY_LICENSES.txt','Licenses/TRADEMARKS.md')) {
        if (!(Test-Path -LiteralPath (Join-Path $output $item))) { throw "Missing $item" }
    }
    $zip = "$output.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($output, $zip)
    Get-FileHash -LiteralPath $zip -Algorithm SHA256 | Format-List Path, Hash
} finally {
    $env:CARGO_BUILD_JOBS = $priorJobs
    Pop-Location
}
