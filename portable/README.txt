WoW Wireless Studio - Portable
==============================

No installation is required.

1. Extract the whole archive to any writable folder.
2. Double-click WoWWirelessStudio.exe to run it.

The application is a single self-contained executable. Settings are stored in
%LOCALAPPDATA%\WoWWirelessStudio\settings.json.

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
