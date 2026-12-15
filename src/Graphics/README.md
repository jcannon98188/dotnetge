# DotNetGE.Graphics

The shared rendering foundation used by the 2D and 3D Renderers.

- Layer: `src/` (runtime).
- ADRs: 0010 (see `docs/adr/`).
- Target: net11.0.
- Skeleton only: the implementation arrives with its engine-v1-build ticket. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Rhi`
