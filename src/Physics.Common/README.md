# DotNetGE.Physics.Common

The physics foundation shared by 2D and 3D.

- Layer: `src/` (runtime).
- ADRs: 0019 (see `docs/adr/`).
- Target: net11.0.
- Holds `BodyType`, `CollisionFilter`, `PhysicsMaterial`, `ContactEvent` and the published System Set names (`PhysicsSystemSets`) that `DotNetGE.Physics2D` (and later 3D) share.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`
