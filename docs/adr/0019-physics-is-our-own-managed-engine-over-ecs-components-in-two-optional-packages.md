# Physics is our own managed engine over ECS Components, in two optional packages

Physics ships as two optional packages, `Physics2D` and `Physics3D`, over a thin shared foundation (collision layers and masks, materials, Contact Events and the System Set conventions). Both are written in managed C# by us, derived from published engine designs (Box2D v3 for 2D; Jolt and Bepu-class designs for 3D) but with our own data layout. A Body's authoritative state (velocity, mass properties, flags, collider parameters) is ordinary unmanaged Components in World chunks (ADR 0002), so Snapshots, Reload, `[Replicated]` marking and Prediction rewind need no physics-specific path. What the solver derives from them lives in a per-World Physics Scene: the broadphase, contact cache with warm-start impulses, islands and constraint graph. The Scene is a pure function of the World's Components: at the start of each step it reconciles itself from Command Buffer sync points and Change Versions (ADR 0013), with no registration API. It is never in a Snapshot, and after a Snapshot restore, a Reload or a Prediction re-run it is rebuilt by that same code path, at the cost of one step of lost warm starting. We chose this over wrapping a native engine because the managed-first rule excludes the dependency, the browser build is fragile, and an opaque engine cannot be Snapshotted, rewound or stepped serial-equivalently. We chose it over a faithful port that keeps its own body store because that store would have to be synced to ours every step. Native engines (Box2D v3, Jolt) are test oracles in CI and dev only, never shipped.

Physics steps once per Fixed Update, inside the FixedUpdate Phase, as ordinary Systems in a published System Set that authors order against; there is no separate physics clock, variable-step mode or engine-level substepping, and smoothing uses the interpolation Tag (ADR 0011). It promises serial-equivalent results (ADR 0003) for the same build on the same platform and nothing across platforms (ADR 0005). Scalar code is the required baseline on every target; any SIMD path must be bit-identical to it (fixed lane order, no fused multiply-add contraction, no hardware-dependent reductions), and one that cannot meet that is not shipped. The solver is built island-based from the start but V1 steps islands serially in a fixed order, so parallel stepping can be added later without changing data layout.

## Integration rules

- **Transform.** A dynamic Body must have no parent (a named error when a Command Buffer applies a parent link to one); physics writes its world position straight to the Transform. Static and kinematic Bodies may be parented, and their resolved world Transform is read at step start. Units, axes and handedness follow ADR 0011. 2D physics works in the XY plane with rotation about Z and ignores Z. A World may hold 2D and 3D Bodies, but the two Physics Scenes never interact.
- **Events and queries.** The step sends Contact Events (begin and end contact, sensor enter and exit), opt-in per Body. Ongoing contacts and Physics Queries (ray, shape cast, overlap) are synchronous calls on the injected per-World Physics Scene and see the state after the latest step.
- **Prediction.** The physics step is a member of the Prediction Set under ADR 0013: a Client rewinds Transform, velocity and sleep state of `Predicted` Bodies, rebuilds the Scene once per re-run (not per tick), and treats Bodies that are not `Predicted` as immovable at their current pose during the re-run. Server lag-compensated queries are not designed here.
- **Replication.** Physics Components are replicated only where the game marks them `[Replicated]`; Colliders, materials and the Scene never are.
- **Shapes as content.** Primitive shapes live inline in the Collider. Convex hulls and triangle meshes are baked Assets (ADR 0017) built by managed code from source meshes, referenced by Asset Reference; the byte formats belong to the content-formats work.

## V1 ships

- **Physics2D (Box2D v3-class):** static, kinematic and dynamic Bodies; circle, capsule, polygon and segment or chain shapes, with compounds; layers and masks, materials, Sensors; continuous collision; revolute, prismatic, distance, weld and mouse or motor joints; Physics Queries; a kinematic character controller.
- **Physics3D (scoped):** the same Body kinds, filtering, materials, Sensors, continuous collision, queries and character controller; sphere, box, capsule and convex hull shapes plus static triangle meshes, with compounds (dynamic Bodies are never concave); fixed, hinge, ball-and-socket, slider and distance joints, with swing-twist limits and motors.

## Deferred, and nothing in V1 precludes it

- Ragdolls (composition over joint limits and skinning), vehicles (a raycast-vehicle layer), soft bodies and cloth (a separate solver and package), height-field terrain (when terrain exists), dynamic concave shapes (bake-time convex decomposition) and parallel stepping of islands.
- Particle collision with the Physics Scene (ADR 0014), and server lag-compensated Physics Queries (ADR 0005).
- Cross-platform bit-exact determinism.

## Considered Options

- **Wrapping a native engine (Jolt, Box2D v3, Bullet):** best simulation quality for the least code, but a native dependency the managed-first rule excludes, a fragile browser build, and no way to Snapshot, rewind or step it serial-equivalently.
- **A faithful C# port with its own body store:** cheapest to verify against its original, but a second copy of body state that must be synced to Components every step and rebuilt for Snapshots and Prediction.
- **Adopting or forking an existing managed engine as it stands:** least work, but its storage, threading and SIMD choices are unchecked against NativeAOT, Mono WASM and our determinism rules, and it would own the layout we need to control.
- **One physics package with 2D as flattened 3D:** less code, but 2D games pay 3D cost and API noise.
- **Physics Scene stored in Snapshots:** exact restore including warm starting, but a large format commitment for derived data, and the rebuild path is needed for Prediction anyway.
- **A registration API for Bodies:** familiar from other engines, but a second source of truth that can drift from the Components.

## Consequences

- Physics Systems in the Prediction Set are subject to ADR 0013's generator rules (no Resource writes, no outside-effect Services).
- A restored run is not bit-identical to an uninterrupted one for the first step after restore; tests that compare them allow a tolerance.
- Conformance suites diff exact functions (narrowphase manifolds, Physics Queries, mass properties, broadphase results) against native oracles within tolerance, test solver behaviour by invariants and scenarios (resting stacks, penetration depth, energy), and run every scene on the scalar and SIMD paths and serially and in parallel, comparing bytes; ADR 0020 supplies the Oracle pinning, recorded outputs and tolerance policy these comparisons use.
- Frame-time budgets on single-threaded Mono WASM are not set here; they are fixed when the packages are planned, using benchmark scenes in CI.
- Code derived from permissively licensed designs needs its attribution notices kept; licences are checked when the packages are planned.
- Amended by ADR 0029: the thin shared foundation is the package `Physics.Common`, which `Physics2D` and `Physics3D` both reference.
