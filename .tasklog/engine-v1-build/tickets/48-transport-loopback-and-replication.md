---
kind: ticket
title: Transport, loopback and replication
status: resolved
blocked_by: [9, 12]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T03:14:55Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0005, 0020, 0033).

**What to build:** The Transport interface and its Conformance Suite (shipped), the loopback Transport, `[Replicated]` Components and `[NetMessage]` messages, and server-authoritative delta replication with full-state join.

**Acceptance criteria**
- [ ] Clients converge to server state over a lossy, reordering loopback Transport (convergence property).
- [ ] A Recording that suspends longer than the timeout makes the client rejoin by full state and resync its tick clock.
- [ ] The loopback Transport passes the Transport Conformance Suite.

## Answer

Implemented and merged into integration/engine-v1-build as 8eb0c76. Loopback Transport with lossy/reordering network simulation, replication convergence (Net suite 27/27 on CoreCLR, NativeAOT and WASM), suspension and rejoin by full state, and Platform Conformance loopback suite 15/15. `.\build.cmd ci` exits 0 on the merged tree. Not done (deferred to later tickets per ADR 0005): quantisation, delta hints, prediction, interpolation, lag compensation. Messages are descriptor-driven and drained with TakeMessages<T>; the "full state on rejoin" assertion is indirect (ClientJoined fires twice); DNGENM005 has no test.
