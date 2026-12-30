# Third-party notices

WoW Wireless Studio's original source code is licensed under PolyForm
Noncommercial 1.0.0 (see `LICENSE`). That license does not cover third-party
software, vendor libraries, trademarks, or official product artwork.

This file records third-party components inspected in the local v0.8.0-beta
working tree on 2026-12-16. Keep it current when dependencies change. A
self-contained release bundles .NET runtime components; ship copies of the
licenses and notices for every bundled component with any binary release.

## Distributed with the local application or self-contained runtime

| Component | Version | License | How it is used | Copyright / source |
| --- | --- | --- | --- | --- |
| System.Management | 8.0.0 | MIT | Direct NuGet package reference in `WoW-Wireless-Studio.csproj` | © Microsoft Corporation; https://github.com/dotnet/runtime |
| System.CodeDom | 8.0.0 | MIT | Transitive dependency resolved through `obj/project.assets.json` | © Microsoft Corporation; https://github.com/dotnet/runtime |
| Microsoft.NET.ILLink.Tasks | 8.0.34 | MIT | Build-time pack resolved in `obj/project.assets.json` | © Microsoft Corporation; https://github.com/dotnet/runtime |
| .NET Runtime (`Microsoft.NETCore.App.Runtime.win-x64`) | 8.0.34 | MIT; bundled components also listed in its THIRD-PARTY-NOTICES.TXT | Bundled by `--self-contained true` | © .NET Foundation and Contributors; https://github.com/dotnet/runtime |
| .NET Windows Desktop Runtime (`Microsoft.WindowsDesktop.App.Runtime.win-x64`) | 8.0.34 | MIT | WPF/WinForms runtime bundled by self-contained publish | © .NET Foundation and Contributors; https://github.com/dotnet/runtime |

The verbatim MIT license and the official `THIRD-PARTY-NOTICES.TXT` shipped
inside the corresponding NuGet packages are preserved under
`docs/third-party/`:

- `docs/third-party/system-management-8.0.0/`
- `docs/third-party/system-codedom-8.0.0/`
- `docs/third-party/dotnet-illink-8.0.34/`
- `docs/third-party/dotnet-runtime-8.0.34/`
- `docs/third-party/dotnet-windowsdesktop-8.0.34/`

## Local build payload — proprietary, not in the public repository

The maintainer's local working copy keeps the factory driver set from
SteelSeries Engine 2.9.2014.1 under `vendor/SteelSeriesDrivers/`, and
`build.ps1` ships it in the local portable package under
`drivers/SteelSeriesDrivers/` next to the `Install-Drivers` helper. These
files are **not committed**: the same-era SteelSeries/Ideazon EULA
("install and use one copy ... in conjunction with the hardware") restricts
copying and distribution, and the full GG-era EULA text has no public URL,
so public redistribution is treated as not permitted:

| Component / material | Version / source | Rights holder / status | Use in project |
| --- | --- | --- | --- |
| `vendor/SteelSeriesDrivers/` (`SteelBus.sys`, `SteelBus64.sys`, `SteelBus.inf`, `SteelBus.cat`, `BSteelLink.dll`, `BSteelSetup.dll`, `BSteelSetupCmd.inst`, `SSEExt.dll`, `x2api.dll`, `System.Data.SQLite.dll`, SAlpha PS/2 and HID driver files) | Extracted from SteelSeries Engine 2.9.2014.1 | © SteelSeries; proprietary. Local use on machines licensed to run the vendor software | Installed by `portable/Install-Drivers.ps1` (SteelBus enumerator + `BSteelLink` COM registration); loaded by `Services/SteelSeriesDeviceService.cs` as a DLL-directory fallback |

The portable zip that bundles them is for licensed machines and should not
be offered as a public download. Public users should install SteelSeries
Engine 2.9.2014.1 from the vendor instead.

## Local development only — not relicensed or distributed by this repository

The following files exist in the local working tree and are needed by the
current application or its branding scripts. They are ignored by Git and must
not be uploaded, released, or included in a public source archive without
written permission from the rights holder.

| Component / material | Version / source | Rights holder / status | Use in project |
| --- | --- | --- | --- |
| `BSteelLink.dll`, `Interop.BSteelLinkLib.dll`, `SSEExt.dll`, `BSteelSetup.dll`, `x2api.dll` | Installed with or extracted from SteelSeries Engine 2.9.2014.1; exact provenance is not documented in this repository | © SteelSeries; proprietary, no redistribution license is included here | `Interop.BSteelLinkLib` is referenced by the `.csproj`; other DLLs are local vendor artifacts |
| `mouse-top*.png`, `mouse-left*.png`, `mouse-right*.png` | Official product artwork recovered from the vendor guide/UI; file-level origin is not fully documented | © SteelSeries / Blizzard; not relicensed | Embedded 3-view mouse illustrations and their upscaled/recolored derivatives |
| `assets/branding/` source photo, app icon, preview images, and generator scripts | `source/mouse-3q.jpg` is identified in the local branding README as an official SteelSeries user-guide render; icon and previews are derived from that photo | Photo and derived pixel content: © SteelSeries / Blizzard; scripts are project-authored but not currently under `LICENSE` | Application icon and presentation assets |

## Not covered by or bundled with the inspected local dependencies

- PyPI packages `numpy` and `Pillow` are used only by the local branding
  scripts under `assets/branding/` to process vendor artwork. They are not
  bundled into the application. Their own licenses apply if those scripts are
  ever published separately.
- Microsoft .NET application framework, WPF, WinForms, and Windows APIs are
  used under their own license terms; only the MIT-licensed self-contained
  runtime files are listed above.
- SteelSeries Engine itself, the mouse firmware, the factory driver files,
  and any manufacturer-provided SDK or profile files are not licensed or
  distributed by this repository. The local `vendor/SteelSeriesDrivers/`
  copies (see above) exist only on the maintainer's machine; public users
  must obtain them from the vendor.

## License texts are authoritative

This inventory is a good-faith engineering record, not legal advice or a
legal opinion. If a license text conflicts with this summary, the license text
controls. Before a release, re-run dependency discovery and update this file
and the copies under `docs/third-party/`.
