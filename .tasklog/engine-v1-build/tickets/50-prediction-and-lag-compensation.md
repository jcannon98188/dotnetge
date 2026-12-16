---
kind: ticket
title: Prediction and lag compensation
status: resolved
blocked_by: [8, 48]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T05:06:45Z
---

## Question

Parent spec: `engine-architecture/spec` (ADR 0005).

**What to build:** Automatic value-only client prediction using the Prediction Set and rewind ring, and server-side lag compensation.

**Acceptance criteria**
- [ ] A predicted client reconciles to the authoritative state under injected latency and loss.
- [ ] Lag-compensated hit checks match a reference on scripted scenarios.
- [ ] The Fixed Update catch-up and tick-clock resync paths are exercised.

## Answer

Implemented and merged into integration/engine-v1-build as dc3c5c2. `.\build.cmd ci` exits 0. Client-side prediction with reconcile and replay, and server-side lag-compensated hit history. (1) Reconcile under 60 ms latency, jitter, 0.2 loss and 0.2 reordering: predicted state matches a sum-of-inputs oracle every frame; misprediction, state older than the ring (snap, no replay) and input for a non-owned Entity (ignored) covered. (2) Lag compensation checked against a script-derived reference at 50, 100 and 200 ms: every rewound shot hits, every shot against current position misses; stale tick refused, future tick gets newest state. (3) Catch-up cap (5) and clock resync after a 400 ms stall, with prediction surviving. Fixed a replay bug where the Client replayed from ticks before any Entity was Predicted. 8 new Cases (Net suite now 35). ProtocolVersion 2, PublicAPI, READMEs and changes/0050 updated. Not done or unverified: no interpolation of other Clients' Entities (not asked); input on reliable channel and state on lossy channel is deliberate; the new Cases were not confirmed on the NativeAOT and WASM hosts beyond CI exit 0.
