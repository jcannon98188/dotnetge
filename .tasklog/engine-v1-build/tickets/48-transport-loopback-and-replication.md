---
kind: ticket
title: Transport, loopback and replication
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [9, 12]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T23:36:20Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0005, 0020, 0033).

**What to build:** The Transport interface and its Conformance Suite (shipped), the loopback Transport, `[Replicated]` Components and `[NetMessage]` messages, and server-authoritative delta replication with full-state join.

**Acceptance criteria**
- [ ] Clients converge to server state over a lossy, reordering loopback Transport (convergence property).
- [ ] A Recording that suspends longer than the timeout makes the client rejoin by full state and resync its tick clock.
- [ ] The loopback Transport passes the Transport Conformance Suite.
