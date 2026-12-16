# DotNetGE.Physics2D

The managed 2D physics engine.

- Layer: `src/` (runtime).
- ADRs: 0019 (see `docs/adr/`).
- Target: net11.0.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.
- ECS layer (engine-v1-build/39): the Components `Pose2D`, `Body2D`, `Collider2D`, `Joint2D` and the singleton `PhysicsSettings2D`; the exclusive System `PhysicsSystems2D.Step` (System Set `Physics2D.Step`, declared writes `Pose2D` and `Body2D`, so a Prediction re-run rewinds them); the derived Physics Scene (`Scene/`), which is per World, rebuilt after Snapshot restore, Reload and a Prediction re-run and never stored in a Snapshot; `PhysicsQueries2D` and `CharacterController2D`. Until the Transform family arrives, `Pose2D` stands in for it.
- Dynamics (`Dynamics/`, `PhysicsWorld2D`, internal): the Box2D v3.1.1 soft-step solver (substeps, relax, restitution, speculative and continuous contacts, 12-colour constraint graph, persistent islands, sleeping), sensors, the six joint kinds, world queries and the character mover. The contact solver has a scalar path and a 4-lane `Vector128` path that give identical bits (no fused multiply-add).
- Known limits: a dynamic Body with a parent is not rejected yet, because no parent Component exists; Contact Events are read with `PhysicsQueries2D.ContactEvents` until the Events facility lands.
- Collision layer (ported from Box2D v3.1.1, all `internal`, verified bit for bit against recorded Box2D outputs in `tests/recordings/box2d/` and against naive references): math, shapes and geometry (mass, AABB, point tests, ray and shape casts, mover planes), convex hull, segment distance, GJK distance, shape cast and time of impact, all twelve manifold functions, the plane solver, and the dynamic AABB tree. The oracle harness is `eng/oracles/box2d/`.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Physics.Common`
