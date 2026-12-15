# DotNetGE.Tools.DevLauncher

The dev launcher: HMR host, recorder and reload.

- Layer: `tools/` (build-time only).
- ADRs: 0004, 0020 (see `docs/adr/`).
- Target: net11.0.
- Skeleton only: the implementation arrives with its engine-v1-build ticket. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
