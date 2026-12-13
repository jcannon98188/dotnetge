---
kind: ticket
title: Physics architecture
status: open
type: grilling
created: 2026-12-11
updated: 2026-12-11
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
