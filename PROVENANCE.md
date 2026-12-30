# Provenance and development record

This is a factual engineering record for WoW Wireless Studio v0.8.0-beta,
compiled from the local working tree on 2026-12-16. It is not a legal opinion
or a license.

## Project authorship and ownership

The C#/WPF application source under `App.xaml`, `App.xaml.cs`, `Models/`,
`Services/`, `Views/`, the build script, and the portable helper are project
files. Before public release, the maintainer must confirm these facts:

- `lovcanon` is the true owner of the source code or has written authority to
  license it.
- The code was not written within the scope of employment, a client contract,
  a university assignment, or a duty of confidentiality that gives another
  party ownership or approval rights.
- No third-party source was copied into the project files or added during
  earlier history. There is currently no `.git` directory in the working copy,
  so there is no Git history available to audit here. If Git history exists
  elsewhere, audit every commit, branch, tag, patch, and contributor record
  before publishing or rewriting history.

The copyright holder, licensing email, and GitHub account are set to
`lovcanon`, `lovcanon@qq.com`, and `lovcanon` for this initial publication.
The owner must confirm that these details are accurate and have authority to
grant the stated licenses before launch.

## Vendor libraries and interface observations

The local README and internal plan state that the interface was recovered from
SteelSeries Engine 2.9.2014.1 and describe `BSteelLink.dll` and
`Interop.BSteelLinkLib.dll` as vendor code. Corroborating observations in the
source:

- `WoW-Wireless-Studio.csproj` directly references
  `assets/Interop.BSteelLinkLib.dll`.
- `Services/SteelSeriesDeviceService.cs` calls methods of the vendor COM
  interface `BSteelLinkLib.BusDriver`, including `EnumerateDevices`,
  `GetDeviceID`, `KKDGetChargerStatus`, `KKDPoolRFStatus`,
  `SetDeviceEntryDirect`, `ClearDeviceEntry`, `SetWOWDpi`,
  `SetWOWBackColor`, `SetWOWLightIntensity`, and `SetWOWLightPulsation`.
- The internal plan explicitly records that an official SSEngineLib file was
  decompiled to determine the `BateryStatusEnum` mapping. The raw decompiled
  output is not present in the inspected tree, but notes and interface details
  derived from it remain in the local source, README, and internal plan.

Before public release, determine whether the vendor's EULA, driver SDK terms,
or any applicable NDA permits these observations and their publication. If it
does not, replace the notes and any derived constants with independently
obtained public specifications or independently observed device behavior, and
avoid publishing decompiled code, strings, or implementation details. Keep a
dated record of what was independently written and what was observed on
hardware.

No vendor DLL is licensed by `LICENSE`. The interfaces and binary files remain
the property of their respective rights holders. The application depends on
the vendor component being installed separately on the user's machine; no
vendor installer is present in this trimmed public source set.

## Artwork and branding

- The C# view model loads `mouse-top`, `mouse-left`, and `mouse-right` images
  from loose files or embedded resources. Earlier notes describe these as
  screenshots or official guide images, with later Lanczos upscaling and
  recoloring. They are therefore treated as derivative vendor artwork.
- The local branding README identifies `source/mouse-3q.jpg` as an official
  SteelSeries user-guide product render. `app-icon-1024.png`,
  `app-icon-compact-256.png`, `app-icon.ico`, and `preview-board.png` are
  derived from that image.
- The UI contains vendor product names and descriptions. See `TRADEMARKS.md`.

All vendor-derived artwork is excluded from the intended public repository.
The application's current build expects those files, so a public source
consumer must provide their own licensed artwork or use a replacement build
path. Before publishing binaries or offering commercial licenses, replace
these assets with original or properly licensed artwork and remove vendor
logos and third-party marks from the project name, icon, package, and domain.

## Private working material excluded from publication

The following are kept out of public commits:

- All vendor DLLs and executables under `assets/`.
- Official product photos, screenshots, upscaled/recolored derivatives, icons,
  and branding scripts under `assets/`.
- `PROJECT_PLAN.md`, which mentions reverse-engineering notes and local
  absolute paths.
- `ui-*.png`, which are local UI verification screenshots.
- `bin/`, `obj/`, `publish/`, `NuGet/`, `.dotnet-home/`, and `_private/`.

Do not upload these items as release assets, embedded archives, Git LFS
objects, or screenshots. A public Git repository should contain the project
source, documentation, public third-party notices, and build instructions,
not the proprietary files listed above.

## Secret and personal-data audit

The shell command `rg` scan of the text source on 2026-12-16 found no obvious
private-key blocks, AWS keys, GitHub tokens, Slack tokens, or API-key values.
It did find absolute Windows paths in the internal plan and project-specific
compatibility notes. This is not proof of absence: re-run a secret scanner on
the complete staged tree, review large text/binary files, and rotate any
credential that appears to have been exposed. Never include a local
`%LOCALAPPDATA%` settings or crash log in the repository; those can contain
device IDs, paths, or timestamps.

## 2026-12-30 addendum: factory drivers bundled in local packages

Starting with v0.10.0-beta, `build.ps1` copies the factory SteelSeries driver
set from the maintainer's licensed local Engine 2.9.2014.1 extraction into
`vendor/SteelSeriesDrivers/` and ships it in the portable package under
`drivers/SteelSeriesDrivers/`, together with the `Install-Drivers.cmd`/`.ps1`
helper that installs the SteelBus enumerator devnode and registers the COM
class.

EULA review on 2026-12-30: the full GG-era EULA has no public URL, but the
same-vendor EULA template of the Engine era (Ideazon/SteelSeries "END-USER
LICENSE AGREEMENT", e.g. Zboard ZBD101 manual) grants only "a personal,
non-exclusive, restricted right to install and use one copy ... solely for
use in conjunction with the hardware" and lists "distribute" and "copy"
among the restricted acts. Public redistribution of the driver binaries is
therefore treated as not permitted, and `vendor/` is ignored by Git: it
exists only in the maintainer's local working copy and feeds the local
portable zip. The vendor binaries remain the property of SteelSeries and
are not licensed by `LICENSE`. The zip is for use on machines licensed to
run SteelSeries Engine and must not be uploaded as a public release asset,
embedded archive, or Git LFS object. Vendor artwork exclusions in
`assets/README.md` are unchanged.
