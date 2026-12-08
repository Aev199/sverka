# Build a restricted Windows executable locally. Never upload this executable to public Releases.
[CmdletBinding()]
param(
    [string]$Marker = $env:SVERKA_STARTUP_MARKER,
    [string]$OutputDirectory = (Join-Path $env:LOCALAPPDATA 'Sverka\build')
)
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw 'Windows is required.' }
if ([string]::IsNullOrWhiteSpace($Marker)) {
    $Marker = Read-Host 'Full UNC path to the corporate startup marker file'
}
if ([string]::IsNullOrWhiteSpace($Marker) -or
    -not $Marker.StartsWith('\\') -or $Marker.StartsWith('\\?\') -or $Marker.StartsWith('\\.\')) {
    throw 'A normal UNC file path is required.'
}
$parts = $Marker.Substring(2).Split([char]'\')
if ($parts.Count -lt 3 -or @($parts | Where-Object { $_ -eq '' -or $_ -eq '.' -or $_ -eq '..' }).Count -ne 0) {
    throw 'A normal UNC file path is required.'
}
if (-not [IO.File]::Exists($Marker)) { throw 'Startup marker is unavailable; no build created.' }

$root = Split-Path -Parent $PSScriptRoot
$previous = [Environment]::GetEnvironmentVariable('SectionAppStartupMarker', 'Process')
$stage = Join-Path ([IO.Path]::GetTempPath()) ('sverka-publish-' + [Guid]::NewGuid().ToString('N'))
Push-Location $root
try {
    # Reuse the existing pinned upstream setup, including patches.
    & (Join-Path $PSScriptRoot 'setup.ps1')
    $env:SectionAppStartupMarker = $Marker
    dotnet publish src/SectionApp/SectionApp.csproj -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -o $stage
    if ($LASTEXITCODE -ne 0) { throw 'Desktop application publish failed.' }
    $exe = Join-Path $stage 'SectionApp.exe'
    if (-not [IO.File]::Exists($exe)) { throw 'Published executable not found.' }
    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    $target = Join-Path $OutputDirectory 'Sverka.exe'
    Copy-Item -LiteralPath $exe -Destination $target -Force
    Write-Host "Ready: $target"
    Write-Host 'Restricted executable: keep it within the corporate network.'
}
finally {
    [Environment]::SetEnvironmentVariable('SectionAppStartupMarker', $previous, 'Process')
    Pop-Location
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
