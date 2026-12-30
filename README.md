# WoW Wireless Studio

An independent, unofficial noncommercial desktop control center for the
SteelSeries World of Warcraft Wireless MMO mouse. This is a **source-available
project, not an OSI-approved open-source project**. Current source revision:
**v0.9.0-beta**.

中文说明见 [README.zh-CN.md](README.zh-CN.md)。

> **Public release status: source-available.** The repository publishes the
> project source and documentation under PolyForm Noncommercial 1.0.0. Binary
> artifacts are withheld from the initial public release pending resolution of
> the vendor interop and artwork questions documented in `PROVENANCE.md`,
> `TRADEMARKS.md`, and `docs/PUBLICATION_CHECKLIST.md`.

## License in plain terms

- Original source and documentation: **PolyForm Noncommercial 1.0.0**
  (`LICENSE`). It permits noncommercial use, modification, and distribution,
  but not commercial use.
- Commercial use requires a separate written agreement and payment. See
  `COMMERCIAL_LICENSE.md`.
- The license is **not** OSI open source. Do not describe the project as
  open-source software.
- Vendor DLLs, firmware, logos, product images, and other vendor materials are
  **not relicensed**. The local build may use them on a machine where the user
  has lawful access, but they are excluded from this repository and from
  public release assets.

## Features

- Live battery percentage decoded from the official firmware levels
  (`Power0 / Power25 / Power50 / Power75 / Power100`), charging state, and RF
  link status
- Clear Offline / Waiting / Charging / On battery status states; no generic
  Unknown placeholder
- System tray icon with battery level, plus toast alerts for low battery,
  charging start, and full charge
- CPI (two stages), polling rate, lift-off distance, and in-game mode
  (disables custom assignments so WoW can bind the extended buttons per
  character; also enable Game Menu → Interface → Mouse → "Detect World of
  Warcraft Gaming Mouse" in WoW)
- Three-view mouse diagram with ten numbered buttons; clicking a numbered
  button highlights and selects it in the mapping list
- Button remapping with per-button reset and a full reset that clears every
  firmware override
- Shortcut recorder in the button editor: click **Record shortcut**, then press
  a combination such as `Ctrl+C`; the firmware receives the official
  press/release sequence across every profile layer
- Button test window (**Test buttons** in the top toolbar): live
  diagram highlighting for every press, per-button click counters,
  deliberate double-click vs. suspected switch-fault counting with an
  adjustable threshold (default 80 ms), scroll up/down counters with
  reverse-jump detection, and a timestamped event log. Uses Raw Input,
  so presses are captured even while the window is in the background
- Optional Desktop / Start Menu shortcuts and "Start with Windows" (minimized
  to the system tray), configurable from the portable helper or in-app
  Settings
- Settings persisted to `%LOCALAPPDATA%\WoWWirelessStudio\settings.json`

## Requirements

- Windows 10 or 11, 64-bit
- The factory SteelSeries drivers from Engine **2.9.2014.1**, now bundled in
  the package under `drivers/SteelSeriesDrivers/`. Run `Install-Drivers.cmd`
  once as administrator, or install SteelSeries Engine 2.9.2014.1 yourself.
  Engine 3 / GG does not provide `BSteelLink`. The driver files ship only in
  the maintainer's local package; public builds should install Engine
  2.9.2014.1 from the vendor.
- No .NET runtime needed for the release build: it is self-contained.

`LICENSE` (PolyForm Noncommercial 1.0.0) covers the project's original
source only. The SteelSeries driver binaries under the maintainer's local
`vendor/SteelSeriesDrivers/` folder are kept out of Git because the vendor
terms do not clearly permit redistribution; they are not licensed by
`LICENSE`.

The Engine does not have to stay open, and it can be installed on any drive:
the app resolves the COM server path from the registry
(`BSteelLink.BusDriver\CLSID`) instead of assuming a fixed path, and falls
back to the bundled `drivers/SteelSeriesDrivers/` folder next to the exe.

## Portable use

`WoW-Wireless-Studio-win-x64.zip` is a green, extract-and-run package. There is
no installer and nothing is copied to `Program Files` or
`%LOCALAPPDATA%\Programs`.

1. Extract the entire zip to any writable folder.
2. Double-click `WoWWirelessStudio.exe`.

The package contains:

| File | Purpose |
| --- | --- |
| `WoWWirelessStudio.exe` | Self-contained single executable with artwork embedded |
| `PortableShortcuts.cmd` | Optional shortcut helper (double-click, no console) |
| `PortableShortcuts.ps1` | Scriptable shortcut / startup helper |
| `Install-Drivers.cmd` | One-time factory driver installer (administrator) |
| `Install-Drivers.ps1` | Scriptable driver installer |
| `drivers/SteelSeriesDrivers/` | Factory SteelSeries driver set from Engine 2.9.2014.1 |
| `README.txt` | Short portable instructions |
| `README.zh-CN.md` | 中文使用与构建说明 |
| `LICENSE`, `THIRD_PARTY_NOTICES.md`, `docs/third-party/` | 许可与第三方通知 |

### Factory driver installation

On a machine built from the maintainer's local payload, run
`Install-Drivers.cmd` once (it asks for administrator rights). It installs
the signed SteelBus enumerator driver from `drivers/SteelSeriesDrivers/` and
registers the `BSteelLink` COM server, so a separate SteelSeries Engine
installation is no longer required. If you already have Engine 2.9.2014.1
installed, you can skip this step.

The bundled driver files are proprietary SteelSeries binaries. This package is
for machines licensed to use SteelSeries Engine; do not publish the zip or the
driver files as public release assets.

### Optional shortcuts and startup

Run `PortableShortcuts.cmd` to open a small checklist:

- **Desktop shortcut**
- **Start Menu shortcut**
- **Start with Windows** — starts minimized in the system tray

The helper only creates or removes links that point at the executable in the
extracted folder. It never copies the application, writes an uninstall entry,
or needs administrator rights.

It can also be driven from PowerShell:

```powershell
powershell -ExecutionPolicy Bypass -File .\PortableShortcuts.ps1
powershell -ExecutionPolicy Bypass -File .\PortableShortcuts.ps1 -NoGui -Desktop -StartMenu -Startup
powershell -ExecutionPolicy Bypass -File .\PortableShortcuts.ps1 -Remove
```

Opening **Settings…** in the app also provides the **Start with Windows**
checkbox. Both controls manage the same per-user startup entry
(`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\WoWWirelessStudio`).

If the portable folder is moved, run `PortableShortcuts.cmd` again to refresh
the shortcut targets and startup path. Settings and crash logs remain in
`%LOCALAPPDATA%\WoWWirelessStudio`; delete that folder to reset the app.

## Build from source

The trimmed public tree contains project source, docs, and third-party
notices, but excludes proprietary vendor libraries and vendor artwork. A local
maintainer copy that has lawful access to those vendor files can build with:

```powershell
.\build.ps1
```

The script restores, builds, publishes a self-contained single file, and
produces both zips under `publish\`. It keeps the NuGet cache inside the
repository `.dotnet-home` / `NuGet` folders, so it works without a writable
`%USERPROFILE%\.nuget`.

A public source checkout must supply its own licensed copies of the vendor
libraries and artwork (or a replacement build path); those vendor files are not
covered by `LICENSE` and are not included in Git or release archives. See
`assets/README.md` and `PROVENANCE.md`.

Manual equivalent:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=None -o publish\win-x64
```

## Project layout

| Path | Purpose |
| --- | --- |
| `Views/` | WPF windows, toast, tray settings, mouse diagram |
| `Services/` | Device access (COM), tray icon, settings storage |
| `Models/` | Device snapshot and settings records |
| `core/` | Portable C11 protocol core shared by macOS/Linux (userspace, no driver) |
| `macos/` | macOS menu-bar app (SwiftUI + IOKit), Swift package sources and tests |
| `linux/` | Linux GTK4 GUI (`wwstudio`) + `wwctl` CLI (hidraw + libusb), Makefile, udev rules |
| `portable/` | Optional shortcut/startup helper and portable end-user notes |
| `docs/` | Third-party license texts, publication checklist, and governance notes |
| `tools/` | Public-repository preflight checks |
| `assets/` | Local-only vendor and artwork files, excluded from public Git |
| `LICENSE`, `TRADEMARKS.md`, `PROVENANCE.md` | Licensing and legal notices |

## Documentation

- `LICENSE` — PolyForm Noncommercial 1.0.0 terms with Required Notices
- `README.zh-CN.md` — 中文说明
- `COMMERCIAL_LICENSE.md` — commercial licensing contact and scope
- `CONTRIBUTING.md` and `CLA.md` — contribution and re-licensing terms
- `THIRD_PARTY_NOTICES.md` — dependency and vendor material inventory
- `docs/third-party/` — verbatim third-party license and notice files
- `docs/CROSS_PLATFORM_PLAN.md` — macOS/Linux architecture, protocol summary, and verification checklist
- `PROVENANCE.md` — factual source and reverse-engineering record
- `TRADEMARKS.md` — independence and trademark position
- `docs/PUBLICATION_CHECKLIST.md` — release hold and pre-publication steps
- `docs/LEGAL_REVIEW.md` — reviewer brief and owner decisions

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| Status shows Offline / Waiting | Make sure the receiver or cable is connected and SteelSeries Engine 2.9.2014.1 has been started once, then press **Refresh**. |
| Device not detected | Check the receiver or cable; verify Engine 2.9.2014.1 is installed (Engine 3 / GG does not provide `BSteelLink`). |
| A button is stuck (e.g. Ctrl held) | Select the button → **Reset button**, or **Reset all** to clear every layer and return to factory behaviour. |
| Last update stops changing | The SteelSeries HID bridge may occasionally fail while another process polls. The app keeps the last good frame, retries automatically, and shows raw codes under **Raw data**. |

Crash reports are written to `%LOCALAPPDATA%\WoWWirelessStudio\crash.log`.
Do not attach those logs or settings files to public issues until you have
removed device identifiers, paths, and other personal data.

## Protocol notes and limitations

The interface was observed from SteelSeries Engine 2 libraries shipped with
2.9.2014.1. Methods used by this project include:

- `IBusDriver.EnumerateDevices`, `GetDeviceID`
- `IBusDriver.KKDGetChargerStatus`, `KKDPoolRFStatus`
- `IBusDriver.SetDeviceEntryDirect`, `ClearDeviceEntry`
- `IBusDriver.SetListenMode`, `SetNullMapping`
- `IBusDriver.KKDMouseResolution`, `KKDLedBrightness`,
  `DiabloLedPulsationSpeed`, `DiabloMouseLiftoffDistance`,
  `KKDUsbPoolingRate`, `KKDSaveProfileSetting`

These notes are interoperability observations and are not a license to any
vendor library. See `PROVENANCE.md` for the open questions that must be
resolved before publication.

- Battery status is reported by the firmware as five discrete levels:
  `0 → 0%`, `1 → 25%`, `2 → 50%`, `4 → 75%`, `8 → 100%`. Values outside those
  official levels are shown as a raw code rather than a guessed percentage.
- Button remapping uses HID usage pages/usages. Single keys, disabled buttons,
  custom HID entries, and multi-key shortcuts (modifiers plus one primary key,
  such as `Ctrl+C`) are supported; timed multi-step macros are not.

## Independence and disclaimer

WoW Wireless Studio is an independent, unofficial project. It is not
affiliated with, sponsored by, endorsed by, certified by, or authorized by
SteelSeries, Blizzard Entertainment, or any of their affiliates. SteelSeries,
World of Warcraft, WoW, Blizzard Entertainment, and related names, logos,
product images, and marks are the property of their respective owners. See
`TRADEMARKS.md` for the full trademark statement.

The software and documentation are provided "as is", without warranty of any
kind. To the extent permitted by law, the maintainer is not liable for any
claim, damage, or other liability arising from use of the project. Nothing in
this repository is legal advice. Users are responsible for complying with
vendor terms, firmware and safety requirements, radio regulations, and
applicable law.
