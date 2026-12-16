# Public repository publication checklist

Prepared: 2026-12-16  
Status: **SOURCE REPOSITORY PUBLIC — binary release remains on hold.**

This checklist records what was found in the local v0.7.0-beta working tree
and what must be completed before the first public push. It is an engineering
and governance checklist, not legal advice.

## 1. Why publication is currently on hold

- There is no `.git` directory in this working copy, so no historical commit
  or contributor record could be audited here.
- The local working copy contains proprietary SteelSeries Engine files under
  `assets/`, including `Interop.BSteelLinkLib.dll`, `BSteelLink.dll`,
  `BSteelSetup.dll`, `SSEExt.dll`, and `x2api.dll`.
- The local README/project plan describe protocol recovery from vendor
  libraries, including decompilation of an official SSEngineLib file to learn
  a battery-status enum. The raw decompiled output is not in the inspected
  tree, but notes and interface details derived from it remain.
- The mouse artwork and app icon are derived from official SteelSeries/Blizzard
  product imagery. The local branding README explicitly calls the source
  photo official product photography.
- `PROVENANCE.md`, `LICENSE`, `COMMERCIAL_LICENSE.md`, and `CLA.md` still
  contain identity/contact placeholders that only the owner can fill.
- The local `build.ps1` creates a portable zip from the executable and helper
  scripts; it does not currently copy `LICENSE`, `THIRD_PARTY_NOTICES.md`, or
  the notices under `docs/third-party/` into that zip.

The vendor files and private working material remain in the local tree where
needed for development, but `.gitignore` excludes them from Git. The public
repository is intended to contain only project-owned source, documentation,
public third-party notices, and build scripts.

## 2. Owner information to complete

Replace all placeholders in the public files before running preflight:

- `LICENSE`: legal copyright owner name and commercial-licensing email.
- `COMMERCIAL_LICENSE.md`: maintainer name, email, and GitHub profile or
  organization.
- `PROVENANCE.md` and `CLA.md`: the same maintainer legal name.

Use a real legal name or the actual legal entity that owns the code, and a
monitored email address you are authorized to use for licensing requests.
These placeholders are intentional blockers: do not push with placeholder
text.

## 3. Ownership and vendor-contract review

Before publication, confirm and document:

- [ ] You are the owner of the project code, or have written authority from
      the owner to license it under `LICENSE` and to offer commercial licenses.
- [ ] The work was not created within employment, a client engagement, a
      university assignment, or a confidentiality obligation that gives
      another party ownership or approval rights.
- [ ] No earlier Git history, patches, or contributor submissions exist
      elsewhere containing vendor binaries, private notes, or third-party code
      without permission. If they do, do not push that history; create a clean
      history from the reviewed tree.
- [ ] You have read the SteelSeries Engine/driver EULA and any applicable SDK
      or NDA terms and have determined whether publishing the interface
      observations in `Services/SteelSeriesDeviceService.cs`, `README.md`, and
      `THIRD_PARTY_NOTICES.md` is permitted. Ask counsel if unclear.
- [ ] If publication of decompilation-derived notes or constants is not
      permitted, replace them with independently obtained public information
      or independently written code based on documented device behavior, and
      record the remediation in `PROVENANCE.md`.
- [ ] Any third-party source snippet or asset added later has its origin,
      author, license, and written permission recorded.

## 4. Vendor files, artwork, and trademarks

- [ ] Never run `git add -f` on `assets/`, `_private/`, `bin/`, `obj/`,
      `publish/`, `NuGet/`, or `.dotnet-home/`.
- [ ] Keep `assets/Interop.BSteelLinkLib.dll`, the other vendor DLLs,
      `assets/mouse-*.png`, and `assets/branding/` out of Git, releases,
      issues, screenshots, and public archives.
- [ ] Before offering a public binary, replace the vendor-derived mouse
      artwork and app icon with original or properly licensed artwork, or
      obtain explicit redistribution permission. The current local executable
      embeds that artwork and the project currently references a vendor COM
      interop assembly, so the current binary is not cleared for public
      redistribution.
- [ ] Evaluate renaming the project, executable, package, namespace, app
      icon, domain, and social handles so they do not contain `WoW`, `World of
      Warcraft`, `SteelSeries`, or `Blizzard` marks or a confusingly similar
      variant. Complete a trademark clearance search before launching a
      public product.
- [ ] Keep `TRADEMARKS.md` and the README independence statement in the public
      repo. A disclaimer reduces confusion but does not itself grant
      trademark rights.

## 5. License and contribution governance

- [ ] Read `docs/LICENSE_DECISION.md`. The public license is PolyForm
      Noncommercial 1.0.0, not an OSI open-source license. Do not describe it
      as open source.
- [ ] Confirm with counsel that the license's noncommercial definition and
      institutional-use carve-outs match your intent. The license permits
      specified nonprofit/educational/public-sector uses and does not stop
      every conceivable commercial actor from using the source.
- [ ] Do not promise a commercial license until a written agreement is signed.
      `COMMERCIAL_LICENSE.md` is an invitation to negotiate, not a license.
- [ ] Have counsel review `CLA.md` before accepting outside pull requests.
      Require the CLA statement in public contributions and keep a record of
      acceptances. If the repo is a personal project with no outside
      contributions yet, confirm all pre-existing code is yours.

## 6. Dependency and release-notice check

The inspected local build resolves MIT-licensed .NET packages and self-contained
.NET 8 runtime packs. The notices are copied under `docs/third-party/`. Before
publishing any binary:

- [ ] Re-check every dependency version in `WoW-Wireless-Studio.csproj`,
      `obj/project.assets.json`, and `NuGet/` after any update.
- [ ] Include `LICENSE`, `THIRD_PARTY_NOTICES.md`, and the full
      `docs/third-party/` notice files in the release zip/installer. Update
      `build.ps1` or add a packaging step so this is automatic; currently it
      packages only the executable, helper scripts, and `README.txt`.
- [ ] Do not copy a vendor DLL into a public release. `build.ps1` copies only
      `WoWWirelessStudio.exe` into `publish/portable`, but the published exe
      may embed managed dependencies; inspect the output before release.
- [ ] Update `THIRD_PARTY_NOTICES.md` for every new package, copied snippet,
      font, icon, or image.

## 7. Preflight before initializing Git

Run from the repository root in PowerShell 7 or Windows PowerShell:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Preflight-PublicRepo.ps1
```

The script must report **PASS** (warnings may remain for legal review). It
checks required documents, unfilled placeholders, forbidden binary/image
extensions, ignored-directory protection, secret-like strings, and known
personal absolute paths. It does not perform a legal review.

Then initialize a fresh repository only from the reviewed tree:

```powershell
git init -b main
git add .
git status --short
git status --ignored --short
git ls-files
git diff --cached --stat
```

Expected behavior:

- `assets/` shows only `assets/README.md` in `git ls-files`; vendor DLLs,
  mouse images, and `branding/` do not appear in the index.
- `_private/`, `bin/`, `obj/`, `publish/`, `NuGet/`, `.dotnet-home/`, and
  `PROJECT_PLAN.md` do not appear in `git ls-files`.
- `docs/third-party/` licenses and notices are present.
- `LICENSE`, `README.md`, `CONTRIBUTING.md`, `CLA.md`,
  `COMMERCIAL_LICENSE.md`, `TRADEMARKS.md`, `THIRD_PARTY_NOTICES.md`,
  `PROVENANCE.md`, and `tools/Preflight-PublicRepo.ps1` are present.

Before every push, run preflight again. If Git reports an existing commit or
remote history, audit it for vendor files and secrets before any push; do not
assume `.gitignore` cleans history that was already committed.

## 8. Public launch hygiene

- [ ] Create the remote repository as private first if possible, inspect the
      pushed file tree and releases, then switch visibility to public.
- [ ] Disable or avoid attaching local build artifacts, screenshots with
      personal data, settings JSON, crash logs, device serials, and test
      captures.
- [ ] Add a security/issue policy warning users not to post logs containing
      device IDs or personal paths without redaction.
- [ ] Enable two-factor authentication on the hosting account and protect the
      default branch after launch.
- [ ] Remember that a published version cannot be un-published from forks or
      mirrors. Obtain legal review and remove every known risk before the
      first public push.

## 9. First-push sign-off

- [ ] Owner/legal name and contact placeholders replaced.
- [ ] `Preflight-PublicRepo.ps1` passes with no blocking errors.
- [ ] Ownership and vendor-contract review completed.
- [ ] No vendor DLL, vendor-derived image, private plan, local path, or
      screenshot is staged or in any Git history to be pushed.
- [ ] No binary release is published until artwork and interop/redistribution
      questions are resolved and third-party notices are packaged.
- [ ] Counsel review completed or a written decision made to proceed with the
      remaining documented risks.

Sign-off date: `________________`  
Reviewed by: `________________`
