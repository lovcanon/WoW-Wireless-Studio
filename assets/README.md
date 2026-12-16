# Assets policy

The `assets/` folder is intentionally excluded from the public source tree,
except for this policy file.

The local working copy uses proprietary SteelSeries Engine libraries and
SteelSeries/Blizzard product artwork so the maintainer can build and test the
application on a licensed machine. Those files are **not** part of this
repository's licensed source and must not be committed, attached to releases,
or redistributed without permission from their respective rights holders.

Typical local-only files include:

- `*.dll` — official SteelSeries Engine interface or COM libraries.
- `mouse-*.png` — official product imagery and recolored/upscaled derivatives.
- `branding/` — an application icon and preview images derived from official
  product photography, plus the scripts that generate them.

These paths are listed in `.gitignore`. Do not bypass the ignore rules with
`git add -f`. Run `tools/Preflight-PublicRepo.ps1` before every push.

See `../PROVENANCE.md` for the factual record of how these materials were used,
and `../docs/PUBLICATION_CHECKLIST.md` for the release hold and remediation
steps.
