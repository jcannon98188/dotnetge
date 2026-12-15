---
kind: ticket
title: Snapshot and the World-owned text store
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [6]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T18:44:41Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0004, 0018, 0033).

**What to build:** Snapshot and restore of a World, and the World-owned text store with generational handles and its sweep. Snapshot is an in-session and HMR tool only, never a save format.

**Acceptance criteria**
- [ ] Restoring a Snapshot at Frame N continues identically to an uninterrupted run (Equivalence Harness).
- [ ] Text store matches a naive reference model under random operation sequences.
- [ ] Stale text handles are detected after the sweep.
- [ ] Runs on CoreCLR, NativeAOT and Mono WASM.
