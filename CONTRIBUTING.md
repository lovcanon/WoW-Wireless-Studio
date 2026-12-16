# Contributing to WoW Wireless Studio

## Licensing of contributions

By submitting a pull request, patch, commit, file, code snippet, documentation
change, or any other contribution to this repository, you agree to the terms of
`CLA.md` for the project's maintainer and the project.

In short, you keep ownership of your contribution, but you grant the maintainer
the rights needed to distribute it under PolyForm Noncommercial 1.0.0 and under
a separate paid commercial license. You confirm that you have the authority to
grant those rights and that the contribution does not include protected
third-party material.

If you are an employee, contractor, student, or affiliated with an organization
that owns or controls your work, obtain permission from that organization
before contributing. Do not sign the CLA on behalf of a company without
authority.

If you do not agree to the CLA, do not submit a contribution. You may open an
issue for discussion without contributing code.

## Do not contribute vendor material

Do not add to this repository any vendor binary, firmware, installer, driver,
SDK, proprietary header, decompiled or disassembled vendor code, official
product image, screenshot, icon, logo, database file, license key, device dump,
or confidential document. This includes "small" excerpts from official
libraries or guides and media extracted from vendor software.

Only contribute code and assets you wrote yourself, that are licensed for
redistribution, and that are compatible with this project's licensing plan.
Describe the source and license of any third-party code or asset in the pull
request.

## Before opening a pull request

1. Read `LICENSE`, `CLA.md`, `PROVENANCE.md`, and `TRADEMARKS.md`.
2. Run `tools/Preflight-PublicRepo.ps1` from PowerShell 7 or Windows
   PowerShell. It must pass with no errors.
3. Ensure no file from `_private/`, `assets/` vendor data, `bin/`, `obj/`,
   `publish/`, `NuGet/`, `.dotnet-home/`, or user-local logs is staged.
4. Confirm that tests/builds you ran did not add untracked output that should
   be ignored.

## Review and acceptance

The maintainer may reject or remove any contribution for legal, licensing,
security, compatibility, or quality reasons. Merely opening a pull request does
not grant the maintainer permission to accept it, and the CLA applies only to
the rights you have authority to grant.
