# Legal review brief

Prepared: 2026-12-16  
Status: **Review recommended before public launch or any commercial offering.**

This document summarizes the facts found while organizing the v0.7.0-beta
materials so a lawyer can focus on the real risk points. It is not legal
advice.

## Project summary

WoW Wireless Studio is a C#/.NET 8 WPF desktop utility for the classic
SteelSeries World of Warcraft Wireless MMO mouse. It reads battery/charging/RF
state and writes button mappings/CPI through a vendor COM interface installed
by SteelSeries Engine 2.9.2014.1. The proposed public license is PolyForm
Noncommercial 1.0.0, with a separate paid commercial license available later.

## Factual findings in the working tree

1. **No Git history was present in this working copy.** `git status` reported
   no `.git` metadata. History, authorship, and prior published artifacts, if
   any exist elsewhere, require separate review.
2. **Vendor binary references.** `assets/` contains `BSteelLink.dll`,
   `Interop.BSteelLinkLib.dll`, `BSteelSetup.dll`, `SSEExt.dll`, and
   `x2api.dll`. `WoW-Wireless-Studio.csproj` references
   `Interop.BSteelLinkLib.dll` and marks it for output copying.
   `Services/SteelSeriesDeviceService.cs` calls `BSteelLinkLib.BusDriver`
   methods. These files are excluded from the proposed public Git tree but
   remain in the local build environment.
3. **Protocol observations from vendor software.** The local README/internal
   plan state the interface was recovered from SteelSeries Engine 2
   libraries, and record that an official SSEngineLib file was decompiled to
   confirm a battery-status enum. No raw decompiled source was found in the
   inspected files, but derived constants and interface details remain in
   source comments/README notes.
4. **Vendor-derived artwork and marks.** The README/branding notes identify
   the mouse three-view images as official artwork with later
   upscaling/recoloring. `assets/branding/source/mouse-3q.jpg` is described as
   official product photography, and the app icon/previews are derived from
   it. The project and executable names include `WoW`, `World of Warcraft`,
   and/or `SteelSeries` references.
5. **Third-party dependencies.** The inspected project references
   `System.Management` 8.0.0 and resolves `System.CodeDom` 8.0.0,
   `Microsoft.NET.ILLink.Tasks` 8.0.34, and self-contained .NET runtime packs
   8.0.34. The local NuGet packages are MIT-licensed; their `LICENSE.TXT` and
   `THIRD-PARTY-NOTICES.TXT` files are copied under `docs/third-party/`.
6. **Automated text scan.** A basic `rg` scan found no obvious private keys,
   AWS keys, GitHub/Slack tokens, or API-key values in the source/docs. This
   was not an exhaustive secret scan. The internal project plan contained
   local Windows absolute paths and was moved out of the public tree.
7. **Release bundle behavior.** `build.ps1` publishes a self-contained
   single-file executable and packages it with helper scripts and README. It
   does not currently include license/third-party notices in the zip, and the
   current binary is not cleared for public redistribution because of vendor
   artwork/interop questions.

## Questions for counsel

1. What does the applicable SteelSeries EULA, driver/SDK license, and any
   confidentiality agreement permit regarding:
   - calling the `BSteelLink` COM server or inspecting its public interface;
   - publishing method names, error/status constants, and interoperability
     notes derived from vendor DLLs;
   - publishing notes based on decompiling a vendor library; and
   - distributing a wrapper that requires the user to install the vendor
     software separately?
2. If the current observations are not clearly permitted, what remediation is
   needed (clean-room rewrite, independent black-box observations, removal of
   derived constants/comments, or vendor permission)? What record should be
   kept?
3. Is PolyForm Noncommercial 1.0.0 appropriate for the intended "public
   source, no commercial use without permission" goal under the laws of the
   likely launch and enforcement jurisdictions? Are the license's
   nonprofit/institutional permissions acceptable?
4. Can the maintainer enforce the noncommercial restriction while using a
   public GitHub repository and prebuilt binaries? What practical enforcement
   or notice improvements do you recommend?
5. Is the proposed `CLA.md` adequate to preserve the right to sell commercial
   licenses for contributions? Is a copyright assignment, corporate CLA, or
   additional language needed?
6. How should the project handle the current `WoW`/`SteelSeries`/`Blizzard`
   naming, icon, and product-image references to reduce trademark confusion
   and copyright risk? What clearance should happen before launching?
7. Do the proposed third-party notices and release packaging satisfy the
   licenses of the self-contained .NET runtime and NuGet packages? What
   additional notice or source-offer obligations, if any, need to be included
   in binary releases?
8. Are there patent, radio-equipment, firmware, safety, or consumer-protection
   issues from battery/CPI/button-remapping/lights-out functionality that
   should be reflected in documentation or release restrictions?

## Recommended disposition before launch

- Treat the vendor DLLs, vendor-derived artwork, and internal plan/screenshots
  as private local development material.
- Do not publish the current binary; first resolve artwork and vendor
  interop/redistribution rights, package required notices, and consider
  renaming the project and icon.
- Do not publish the interface notes until their provenance and contractual
  permissibility are reviewed; remove or independently reconstruct any
  decompilation-derived material if needed.
- Keep the noncommercial license and CLA in place, but do not promise a
  commercial license until counsel approves the CLA and vendor-derived assets
  are replaced or cleared.
- Record the reviewer's decisions and remediation changes in this file or an
  associated dated memo.

## Documents reviewed

- `README.md` (original local version before publication cleanup)
- `PROJECT_PLAN.md` (now at `_private/internal/PROJECT_PLAN.md`)
- `WoW-Wireless-Studio.csproj`
- `Services/SteelSeriesDeviceService.cs`
- `Views/MouseDiagramView.xaml.cs`
- `assets/branding/README.md` (local private asset folder)
- `assets/branding/build.py`, `build_preview.py`, `inspect_pe_icon.py`
- `portable/PortableShortcuts.ps1` and `portable/README.txt`
- `build.ps1`
- NuGet package metadata and license/notice files for resolved dependencies
