<#
    Builds and packages WoW Wireless Studio.

    Produces:
        publish\win-x64\WoWWirelessStudio.exe        portable single file
        publish\portable\...                         portable payload + optional shortcut helper
        publish\WoW-Wireless-Studio-win-x64.zip      portable zip + bundled factory drivers
#>
[CmdletBinding()]
param(
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Set-Location $root

# Keep NuGet/CLI state inside the repository so the build works on machines
# where %USERPROFILE%\.nuget is missing or read-only.
$env:DOTNET_CLI_HOME = Join-Path $root '.dotnet-home'
$env:NUGET_PACKAGES   = Join-Path $root 'NuGet'

$version = ([xml](Get-Content (Join-Path $root 'WoW-Wireless-Studio.csproj'))).Project.PropertyGroup.Version
Write-Host "Building $version" -ForegroundColor Cyan

dotnet build -c Release -v minimal
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

$portableDir = Join-Path $root 'publish\win-x64'
if (Test-Path $portableDir) { Remove-Item $portableDir -Recurse -Force }

dotnet publish -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -p:EnableCompressionInSingleFile=true `
    -o $portableDir
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

$portablePackageDir = Join-Path $root 'publish\portable'
if (Test-Path $portablePackageDir) { Remove-Item $portablePackageDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $portablePackageDir | Out-Null

Copy-Item (Join-Path $portableDir 'WoWWirelessStudio.exe') $portablePackageDir -Force
Copy-Item (Join-Path $root 'portable\PortableShortcuts.ps1') $portablePackageDir -Force
Copy-Item (Join-Path $root 'portable\PortableShortcuts.cmd') $portablePackageDir -Force
Copy-Item (Join-Path $root 'portable\Install-Drivers.ps1') $portablePackageDir -Force
Copy-Item (Join-Path $root 'portable\Install-Drivers.cmd') $portablePackageDir -Force
Copy-Item (Join-Path $root 'portable\README.txt') $portablePackageDir -Force
Copy-Item (Join-Path $root 'README.zh-CN.md') $portablePackageDir -Force
Copy-Item (Join-Path $root 'LICENSE') $portablePackageDir -Force
Copy-Item (Join-Path $root 'THIRD_PARTY_NOTICES.md') $portablePackageDir -Force
Copy-Item (Join-Path $root 'TRADEMARKS.md') $portablePackageDir -Force
Copy-Item (Join-Path $root 'PROVENANCE.md') $portablePackageDir -Force

$portableNoticesDir = Join-Path $portablePackageDir 'docs\third-party'
if (Test-Path -LiteralPath $portableNoticesDir) { Remove-Item -LiteralPath $portableNoticesDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $portableNoticesDir | Out-Null
Copy-Item -Path (Join-Path $root 'docs\third-party\*') -Destination $portableNoticesDir -Recurse -Force

$vendorDriversSource = Join-Path $root 'vendor\SteelSeriesDrivers'
if (-not (Test-Path $vendorDriversSource)) { throw "Factory driver payload not found: $vendorDriversSource" }
$vendorDriversTarget = Join-Path $portablePackageDir 'drivers\SteelSeriesDrivers'
New-Item -ItemType Directory -Force -Path $vendorDriversTarget | Out-Null
Copy-Item -Path (Join-Path $vendorDriversSource '*') -Destination $vendorDriversTarget -Recurse -Force

foreach ($obsolete in @(
    'WoW-Wireless-Studio-win-x64.zip',
    'WoW-Wireless-Studio-Setup.zip'
)) {
    $path = Join-Path $root "publish\$obsolete"
    if (Test-Path $path) { Remove-Item $path -Force }
}
$obsoleteInstallerDir = Join-Path $root 'publish\installer'
if (Test-Path $obsoleteInstallerDir) { Remove-Item $obsoleteInstallerDir -Recurse -Force }

$packageZip = Join-Path $root 'publish\WoW-Wireless-Studio-win-x64.zip'
$stagingDir = Join-Path ([System.IO.Path]::GetTempPath()) ("WoW-Wireless-Studio-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $stagingDir | Out-Null
try {
    Compress-Archive -Path (Join-Path $portablePackageDir '*') -DestinationPath $packageZip -CompressionLevel Optimal
    Expand-Archive -LiteralPath $packageZip -DestinationPath $stagingDir
    $packagedExe = Join-Path $stagingDir 'WoWWirelessStudio.exe'
    if (-not (Test-Path -LiteralPath $packagedExe)) { throw 'Portable archive is missing WoWWirelessStudio.exe.' }
    foreach ($requiredFile in @(
        'LICENSE',
        'THIRD_PARTY_NOTICES.md',
        'docs\third-party\dotnet-runtime-8.0.34\THIRD-PARTY-NOTICES.TXT',
        'docs\third-party\system-management-8.0.0\LICENSE.TXT',
        'Install-Drivers.cmd',
        'Install-Drivers.ps1',
        'drivers\SteelSeriesDrivers\BSteelLink.dll',
        'drivers\SteelSeriesDrivers\BSteelSetup.dll',
        'drivers\SteelSeriesDrivers\SteelBus.inf',
        'drivers\SteelSeriesDrivers\SteelBus64.sys',
        'drivers\SteelSeriesDrivers\SteelBus.cat'
    )) {
        if (-not (Test-Path -LiteralPath (Join-Path $stagingDir $requiredFile))) { throw "Portable archive is missing required file: $requiredFile" }
    }
    $process = Start-Process -FilePath $packagedExe -ArgumentList '--minimized' -WorkingDirectory $stagingDir -PassThru
    Start-Sleep -Seconds 3
    if ($process.HasExited) { throw "Portable executable exited during smoke test with code $($process.ExitCode)." }
    Stop-Process -Id $process.Id -Force
    Wait-Process -Id $process.Id -Timeout 10 -ErrorAction SilentlyContinue
    Write-Host 'Portable archive smoke test passed (launched minimized).' -ForegroundColor Green
} finally {
    for ($attempt = 0; $attempt -lt 10 -and (Test-Path -LiteralPath $stagingDir); $attempt++) {
        try {
            Remove-Item -LiteralPath $stagingDir -Recurse -Force -ErrorAction Stop
        } catch {
            Start-Sleep -Milliseconds 400
        }
    }
}

Get-ChildItem (Join-Path $root 'publish') -File |
    Select-Object Name, @{n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } } |
    Format-Table -AutoSize
