<#
    Installs the factory SteelSeries drivers bundled with this portable package.

    - Creates the root\steelbusdrv devnode (if missing) and installs the signed
      SteelBus enumerator driver from drivers\SteelSeriesDrivers\SteelBus.inf.
    - Registers the BSteelLink COM server (BSteelLink.dll) with regsvr32.

    Requires administrator rights; self-elevates when double-clicked.
    Nothing outside the driver store / COM registration is modified.
#>
[CmdletBinding()]
param(
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'

$identity = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $identity.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host 'Requesting administrator rights...' -ForegroundColor Yellow
    Start-Process powershell.exe -Verb RunAs -ArgumentList @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`""
    )
    return
}

$driverDir = Join-Path $PSScriptRoot 'drivers\SteelSeriesDrivers'
$infPath = Join-Path $driverDir 'SteelBus.inf'
$bsteelPath = Join-Path $driverDir 'BSteelLink.dll'
foreach ($required in @(
    $infPath,
    $bsteelPath,
    (Join-Path $driverDir 'SteelBus64.sys'),
    (Join-Path $driverDir 'SteelBus.cat')
)) {
    if (-not (Test-Path -LiteralPath $required)) { throw "Missing driver file: $required" }
}

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace WowDriverInstaller
{
    public static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVINFO_DATA
        {
            public uint cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        public static bool InstallOrUpdate(string infPath, string hardwareId, bool createDevnode, out int errorCode, out bool rebootRequired)
        {
            errorCode = 0;
            rebootRequired = false;

            if (createDevnode)
            {
                Guid classGuid = Guid.Empty;
                StringBuilder className = new StringBuilder(256);
                uint requiredSize;
                if (!SetupDiGetINFClassW(infPath, ref classGuid, className, (uint)className.Capacity, out requiredSize))
                { errorCode = Marshal.GetLastWin32Error(); return false; }

                IntPtr deviceInfoSet = SetupDiCreateDeviceInfoList(ref classGuid, IntPtr.Zero);
                if (deviceInfoSet == new IntPtr(-1))
                { errorCode = Marshal.GetLastWin32Error(); return false; }

                try
                {
                    SP_DEVINFO_DATA deviceInfoData = new SP_DEVINFO_DATA();
                    deviceInfoData.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
                    if (!SetupDiCreateDeviceInfoW(deviceInfoSet, className.ToString(), ref classGuid, null, IntPtr.Zero, 0x1, ref deviceInfoData))
                    { errorCode = Marshal.GetLastWin32Error(); return false; }

                    byte[] hardwareIdBuffer = Encoding.Unicode.GetBytes(hardwareId + "\0\0");
                    if (!SetupDiSetDeviceRegistryPropertyW(deviceInfoSet, ref deviceInfoData, 0x1, hardwareIdBuffer, (uint)hardwareIdBuffer.Length))
                    { errorCode = Marshal.GetLastWin32Error(); return false; }

                    if (!SetupDiCallClassInstaller(0x19, deviceInfoSet, ref deviceInfoData))
                    { errorCode = Marshal.GetLastWin32Error(); return false; }
                }
                finally
                {
                    SetupDiDestroyDeviceInfoList(deviceInfoSet);
                }
            }

            if (!UpdateDriverForPlugAndPlayDevicesW(IntPtr.Zero, hardwareId, infPath, 0x1, out rebootRequired))
            { errorCode = Marshal.GetLastWin32Error(); return false; }

            return true;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetINFClassW(string infName, ref Guid classGuid, StringBuilder className, uint classNameSize, out uint requiredSize);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid classGuid, IntPtr hwndParent);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiCreateDeviceInfoW(IntPtr deviceInfoSet, string deviceName, ref Guid classGuid, string deviceDescription, IntPtr hwndParent, uint creationFlags, ref SP_DEVINFO_DATA deviceInfoData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, uint property, byte[] propertyBuffer, uint propertyBufferSize);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiCallClassInstaller(uint installFunction, IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("newdev.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool UpdateDriverForPlugAndPlayDevicesW(IntPtr hwndParent, string hardwareId, string fullInfPath, uint installFlags, out bool rebootRequired);
    }
}
'@

$hardwareId = 'root\steelbusdrv'
$existingDevice = Get-PnpDevice -ErrorAction SilentlyContinue |
    Where-Object { $_.InstanceId -like 'ROOT\STEELBUSDRV*' }

$errorCode = 0
$rebootRequired = $false
$ok = [WowDriverInstaller.NativeMethods]::InstallOrUpdate(
    $infPath, $hardwareId, ($null -eq $existingDevice), [ref]$errorCode, [ref]$rebootRequired)
if (-not $ok) {
    throw "SteelBus driver installation failed (Win32 error $errorCode). If the error is 0xE0000247 or a signature error, install SteelSeries Engine 2.9.2014.1 once instead."
}
Write-Host 'SteelBus enumerator driver installed.' -ForegroundColor Green

$regsvr32 = Join-Path $env:windir 'System32\regsvr32.exe'
$process = Start-Process -FilePath $regsvr32 -ArgumentList @('/s', "`"$bsteelPath`"") -Wait -PassThru
if ($process.ExitCode -ne 0) { throw "regsvr32 failed to register BSteelLink.dll (exit code $($process.ExitCode))." }

if (-not (Test-Path 'Registry::HKEY_CLASSES_ROOT\BSteelLink.BusDriver\CLSID')) {
    throw 'BSteelLink COM class was not registered.'
}
Write-Host 'BSteelLink COM server registered.' -ForegroundColor Green

if ($rebootRequired) {
    Write-Host 'Windows requested a reboot to finish driver installation.' -ForegroundColor Yellow
}
Write-Host 'Done. You can now start WoWWirelessStudio.exe.' -ForegroundColor Green

if (-not $NoPause) {
    Read-Host 'Press Enter to close'
}
