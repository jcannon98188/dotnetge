---
kind: feature
packages: DotNetGE.Physics.Common, DotNetGE.Physics2D
---
`DotNetGE.Physics2D` adds the managed 2D physics package (ADR 0019): the unmanaged Components `Pose2D`, `Body2D`, `Collider2D`, `Joint2D` and `PhysicsSettings2D`, the exclusive System `PhysicsSystems2D.Step` in the Prediction Set `Physics2D.Step` that reconciles a derived Physics Scene with the Components and takes one step per Fixed Update, `PhysicsQueries2D` (ray casts, overlaps, shape casts and the Contact Events of the last step), and `CharacterController2D`, a kinematic capsule mover. The simulation is a port of Box2D v3.1.1 (soft-step solver, continuous collision, sleeping, six joint kinds), checked against recorded Box2D outputs within named tolerances; the scalar and the SIMD solver give identical results. `DotNetGE.Physics.Common` adds the types the 2D and the 3D packages share: `BodyType`, `CollisionFilter`, `PhysicsMaterial`, `ContactEvent` and `PhysicsSystemSets`.
