# License decision record

Date: 2026-12-16

## Objective

Make the project's original source publicly readable on GitHub while:

- allowing personal, hobby, educational, and other noncommercial use;
- **not** granting a general commercial-use license;
- preserving the maintainer's ability to offer separate paid commercial
  licenses later; and
- avoiding any implication that the project or its license covers vendor
  software, firmware, trademarks, or artwork.

## Decision

Use **PolyForm Noncommercial 1.0.0** for project-owned source code and
documentation, with separate commercial licensing available only by a written
agreement.

## Why this license

| Option | Why it was not selected for this goal |
| --- | --- |
| MIT / BSD / Apache-2.0 | Permissive open-source licenses expressly allow commercial use, modification, and redistribution. |
| GPL / LGPL / AGPL | Copyleft licenses allow commercial use. They can require source disclosure in some scenarios but do not prohibit selling or commercial exploitation. |
| Creative Commons BY-NC | Not designed primarily for software and source-code distribution; use a software-specific license instead. |
| PolyForm Strict 1.0.0 | Restricts distribution and changes so heavily that it is a poor fit for a public collaboration repository. |
| PolyForm Internal Use / Small Business | Permit certain commercial entities or internal business use; does not express a pure noncommercial public grant. |
| BUSL / FSL | Can permit some commercial use during a delay period and later convert to an open-source license; not a permanent bar on commercial use. |
| Proprietary/no license | Safest against reuse in some respects, but does not achieve the goal of a public, source-available GitHub project. |

PolyForm Noncommercial is a plain-language, standardized source-available
license that allows noncommercial purposes, changes, and distribution while
withholding commercial permission. It includes a patent license, a patent
defense termination clause, and a warranty/liability disclaimer. It is not an
OSI-approved open-source license, and the project must not be marketed as
"open source."

## Important limits of the license

- It is not absolute: the license defines permitted noncommercial purposes
  broadly and includes specific rules for charitable, educational, public
  research, public safety/health, environmental, and government institutions.
- It is a license, not a technical restriction. It cannot make copied source
  impossible to use, prevent all infringement, or guarantee a court will
  enforce it in every jurisdiction.
- A published version remains available under the license that accompanied
  it. Later license changes cannot revoke rights already granted for that
  version.
- It only covers rights the licensor actually owns or can license. It does
  not cover vendor DLLs, vendor interfaces, firmware, product photos,
  trademarks, or third-party components.
- Do not edit the official PolyForm text except for adding accurate Required
  Notice lines; the official project states that modified licenses must
  remove all PolyForm branding.

## Commercial licensing and contributions

To preserve the ability to sell commercial licenses, the project needs the
right to relicense every project-owned contribution. `CLA.md` is a template
for that purpose and should be reviewed by qualified counsel before accepting
outside contributions. The current repository has no `.git` history in this
working copy, so ownership of pre-existing code and any prior contributions
must be confirmed separately.

Even with a valid CLA, the maintainer can license only the original project
code. Before selling a commercial license or distributing a binary, the
maintainer must replace or obtain permission for all vendor-derived assets and
must not bundle vendor DLLs without authorization.

## Required next actions

1. Confirm that the filled identity details (`lovcanon`, `lovcanon@qq.com`,
   and GitHub account `lovcanon`) in `LICENSE`, `COMMERCIAL_LICENSE.md`,
   `PROVENANCE.md`, and `CLA.md` are accurate and belong to the rights
   holder.
2. Have counsel check the choice under the laws of the intended launch
   jurisdiction and confirm the notice wording.
3. Complete `docs/LEGAL_REVIEW.md` and `docs/PUBLICATION_CHECKLIST.md` before
   making the repository public.
