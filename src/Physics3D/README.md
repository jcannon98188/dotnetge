# DotNetGE.Physics3D

The managed 3D physics engine.

- Layer: `src/` (runtime).
- ADRs: 0019 (see `docs/adr/`).
- Target: net11.0.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.
- ECS layer (engine-v1-build/40): the Components `Pose3D`, `Body3D`, `Collider3D`, `Joint3D` and the singleton `PhysicsSettings3D`; the exclusive System `PhysicsSystems3D.Step` (System Set `Physics3D.Step`, declared writes `Pose3D` and `Body3D`, so a Prediction re-run rewinds them); the derived Physics Scene (`Scene/`), which is per World, rebuilt after Snapshot restore, Reload and a Prediction re-run and never stored in a Snapshot; `PhysicsQueries3D` and `CharacterController3D`. Until the Transform family arrives, `Pose3D` stands in for it.
- Collision assets: hulls and triangle meshes are baked assets that a Collider names by Asset Reference. Until the asset pipeline delivers them, `CollisionAssets3D.RegisterHull` and `RegisterMesh` hand out the handles a `Collider3D` holds.
- Dynamics (`Dynamics/`, `PhysicsWorld3D`, internal): a sequential-impulse solver with Jolt's constants and step order (gravity and damping, broad phase, speculative contacts, islands, warm starting, velocity iterations of joints then contacts, integration, position iterations, contact cache, sleeping), continuous collision of `Bullet` Bodies against static and kinematic shapes, sensors, the six joint kinds, and world queries. The support functions have a scalar path and a SIMD path that give identical bits (fixed lane order, no fused multiply-add).
- Collision layer (`Collision/`, `Geometry/`, `Math/`, all `internal`): shapes with mass properties, convex hull building, GJK distance, SAT, contact manifolds with the mesh internal-edge fix, ray casts and shape casts. The results are checked against recorded Jolt outputs in `tests/recordings/jolt/`; the harness is `eng/oracles/jolt/` (see its README for provenance and for where the engine and Jolt differ).
- Known limits: a dynamic Body with a parent is not rejected yet, because no parent Component exists; Contact Events are read with `PhysicsQueries3D.ContactEvents` until the Events facility lands; joint springs, position-mode motors and twist limits are not implemented; continuous collision does not cover dynamic against dynamic.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Physics.Common`
