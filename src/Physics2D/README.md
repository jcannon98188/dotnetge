# DotNetGE.Physics2D

The managed 2D physics engine.

- Layer: `src/` (runtime).
- ADRs: 0019 (see `docs/adr/`).
- Target: net11.0.
- Skeleton only: the implementation arrives with its engine-v1-build ticket. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.
- Collision layer (ported from Box2D v3.1.1, all `internal`, verified bit for bit against recorded Box2D outputs in `tests/recordings/box2d/` and against naive references): math, shapes and geometry (mass, AABB, point tests, ray and shape casts, mover planes), convex hull, segment distance, GJK distance, shape cast and time of impact, all twelve manifold functions, the plane solver, and the dynamic AABB tree. The oracle harness is `eng/oracles/box2d/`.

Allowed references: `DotNetGE.Core`, `DotNetGE.Physics.Common`
