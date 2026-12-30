WoW Wireless Studio - Portable
==============================

No installation is required.

1. Extract the whole archive to any writable folder.
2. Double-click WoWWirelessStudio.exe to run it.

The application is a single self-contained executable. Settings are stored in
%LOCALAPPDATA%\WoWWirelessStudio\settings.json.

Factory drivers
---------------
The package bundles the original SteelSeries driver set (from SteelSeries
Engine 2.9.2014.1) under drivers\SteelSeriesDrivers.

If SteelSeries Engine 2.9.2014.1 is not installed on this machine, run
Install-Drivers.cmd once. It asks for administrator rights, installs the
signed SteelBus enumerator driver, and registers the BSteelLink COM server.
You can also run it from a terminal:

  powershell -ExecutionPolicy Bypass -File Install-Drivers.ps1 -NoPause

The bundled driver files are proprietary SteelSeries binaries for licensed
machines only. Do not redistribute them publicly.

Optional shortcuts
------------------
Double-click PortableShortcuts.cmd and tick any of:

* Desktop shortcut
* Start Menu shortcut
* Start with Windows (minimized in the system tray)

The script only creates or removes shortcuts for this portable folder. It does
not copy the application anywhere, create an uninstall entry, or require
administrator rights.

You can also run it from a terminal:

  powershell -ExecutionPolicy Bypass -File PortableShortcuts.ps1
  powershell -ExecutionPolicy Bypass -File PortableShortcuts.ps1 -Desktop -StartMenu
  powershell -ExecutionPolicy Bypass -File PortableShortcuts.ps1 -NoGui -Desktop -Startup
  powershell -ExecutionPolicy Bypass -File PortableShortcuts.ps1 -Remove

Startup can also be switched on or off inside the application:
Settings... -> Startup -> Launch WoW Wireless Studio when I sign in.

If you move or rename this folder after creating shortcuts, run
PortableShortcuts.cmd again to update them.
