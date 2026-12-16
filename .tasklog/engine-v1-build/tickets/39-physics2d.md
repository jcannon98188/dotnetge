---
kind: ticket
title: Physics2D
status: resolved
blocked_by: [3, 8]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T23:43:23Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0019, 0020).

**What to build:** The managed 2D physics package: a derived Physics Scene, one step per Fixed Update inside the Prediction Set.

**Acceptance criteria**
- [ ] Manifolds and step results stay within named tolerances of Box2D v3 (recorded outputs, drift-checked).
- [ ] Snapshot restore continues within the first-step tolerance.
- [ ] Scalar and SIMD paths agree.

## Answer

Merged into integration/engine-v1-build (3f981dd); build.cmd ci exit 0. Physics2D: Box2D v3.1.1 collision layer, dynamics (soft-step solver) and joints ported to C#, ECS integration (Scene/queries, Snapshot restore, Prediction re-run, scalar/SIMD byte-identical), character mover; 109 Physics2D Cases pass on CoreCLR. Step/collision Cases match Box2D recordings within named tolerances in tolerances.json (box2d-exact set to 1e-30 because the checker rejects 0). Not done/unverified: Box2D recordings come from a one-off local MSVC build of v3.1.1 and are not in eng/oracles/manifest.json or recordings.json (no hash-pinned binary), so no drift check (see eng/oracles/box2d/README.md); NativeAOT and WASM not run here; Pose2D stands in for the Transform family until ticket 21; no "dynamic body must be unparented" error (no Parent component); Contact Events read via PhysicsQueries2D.ContactEvents (no Events facility); revolute target angle and prismatic target translation fixed at 0; joint scenes matched only within oracle tolerances; scalar worst case 19.7 ms on a 1035-body pyramid, not investigated.
