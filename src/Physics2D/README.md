# DotNetGE.Physics2D

The managed 2D physics engine.

- Layer: `src/` (runtime).
- ADRs: 0019 (see `docs/adr/`).
- Target: net11.0.
- Skeleton only: the implementation arrives with its engine-v1-build ticket. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Physics.Common`
