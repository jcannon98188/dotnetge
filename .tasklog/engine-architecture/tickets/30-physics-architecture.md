---
kind: ticket
title: Physics architecture
status: resolved
type: grilling
created: 2026-12-11
updated: 2026-12-13T15:27:43Z
---

## Question

Decide how physics fits the engine, 2D and 3D, under the standing constraints (managed-first, NativeAOT and trim-safe, Mono WASM in the browser, agent-built with automated oracles).

Questions to settle:
- Own managed physics, an optional package, or wrapping an existing engine: any native dependency needs a recorded decision against the managed-first rule, and what test oracles could be used (a native engine as an oracle only).
- 2D and 3D: one package or two, and what is in V1 (rigid bodies, colliders, queries and raycasts, joints, character control).
- Integration with the Fixed Update Phase, the ECS (Components, Systems, deterministic serial-equivalent scheduling, ADR 0003), collision Events, and Transforms (ADR 0011).
- Determinism, Snapshots and replication, and how Prediction and the Prediction Set rewind physics state (ADRs 0005 and 0013).
- Performance on single-threaded Mono WASM.
- Particle collision with the physics world, which ADR 0014 deferred.

## Comments

Grilling log (session 1)

- Settled (user): physics is our own managed code, derived from published engine designs (Box2D v3-class for 2D, Jolt/Bepu-class ideas for 3D) with our own data layout integrated into ECS storage (ADR 0002). No wrapped native engine; native engines (Box2D v3, Jolt) are test oracles only, never shipped. Exact narrowphase, raycast, mass-property and broadphase outputs are diffed against oracles; solver behaviour is tested by invariants and scenarios.
- Open and re-asked: two optional packages (Physics2D, Physics3D) over a thin shared foundation; serial-equivalent determinism (same build, same platform); one physics step per Fixed Update in an orderable System Set.
- Not yet asked: Prediction rewind of physics, particle collision, performance on single-threaded Mono WASM, shape asset baking (ticket 34), glossary and ADR wording.
- To verify before the ADR: licences of the designs we derive from (attribution notices).

- Settled (user, later in session 1): two optional packages `Physics2D` and `Physics3D` over a thin shared foundation, both on the V1 list; physics promises serial-equivalent determinism for the same build on the same platform (no cross-platform bit-exactness); physics steps once per Fixed Update in a published System Set authors can order against, with no separate clock and smoothing through the existing interpolation Tag (ADR 0011).

- Settled (user, session 1, round 2): Q5 authoritative body state is unmanaged Components, the broadphase, contact cache, islands and constraint graph are a derived per-World physics scene rebuilt after Snapshot restore, Reload or Prediction re-run and kept out of Snapshots (one step of lost warm starting accepted). Q6 dynamic bodies must be unparented (named error on violation); static and kinematic may be parented and are read from the resolved world Transform at step start; write-back goes through Transform. Q7 begin and end contact Events plus sensor enter and exit, opt-in per body; ongoing contacts and raycast, shape cast and overlap are synchronous calls on the injected per-World scene. Q8 2D V1 is the Box2D v3 feature set (bodies, circle, capsule, polygon, segment or chain, compounds, layers and masks, materials, sensors, continuous collision, revolute, prismatic, distance, weld and mouse or motor joints, queries, kinematic character controller). Q9 (revised) 3D V1 is rigid bodies with sphere, box, capsule and convex hull plus static triangle meshes, compounds, the same filtering, materials and sensors, continuous collision, fixed, hinge, ball-and-socket, slider and distance joints plus swing-twist limits and motors, queries, kinematic character controller, and an island-based solver structure stepped serially; ragdolls, vehicles, soft bodies and cloth, height-field terrain, dynamic concave shapes and parallel stepping come later. Q10 the physics step is in the Prediction Set under ADR 0013 (rewinds Transform, velocity and sleep state on Predicted bodies, scene rebuilt once per re-run, non-Predicted bodies immovable during re-runs); lag-compensated queries go to the networking follow-up. Q11 primitives inline in the collider Component, hulls and meshes are baked Assets built by managed code, formats left to the content-formats ticket. Q12 scalar path is the required baseline, SIMD paths must be bit-identical to it (no FMA contraction, fixed lane order), frame-time budgets set when the package is planned using CI benchmark scenes. Q13 no Particle coupling in V1, particle collision stays in Not yet specified.

## Answer

Physics ships as two optional packages, Physics2D and Physics3D, over a thin shared foundation, written in managed C# by us from published engine designs with our own data layout (ADR 0019). Authoritative Body state is unmanaged Components, so Snapshots, Reload, replication and Prediction rewind need no physics-specific path; the solver's derived state is a per-World Physics Scene, rebuilt from Components and Change Versions after a restore, Reload or Prediction re-run and never stored. Physics steps once per Fixed Update in a System Set authors can order against, with serial-equivalent results for the same build on the same platform and SIMD paths bit-identical to the scalar baseline. Dynamic Bodies are unparented; Contact Events are opt-in per Body and Physics Queries are synchronous calls on the Scene. The step is in the Prediction Set (non-Predicted Bodies immovable during re-runs). Primitive shapes are inline, hulls and meshes are baked Assets. V1 is the Box2D v3 feature set in 2D and a scoped rigid-body engine in 3D; ragdolls, vehicles, soft bodies, height-fields, dynamic concave shapes, parallel stepping, particle collision and lag-compensated queries come after. Native engines are test oracles only. Glossary terms Body, Collider, Sensor, Contact Event, Physics Scene and Physics Query added.
