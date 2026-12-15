# DotNetGE.Animation

Cosmetic animation evaluated into a derived pose. Never references a Renderer.

- Layer: `src/` (runtime).
- ADRs: 0028 (see `docs/adr/`).
- Target: net11.0.
- Skeleton only: the implementation arrives with its engine-v1-build ticket. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Sampling`
