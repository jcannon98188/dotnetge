---
kind: ticket
title: Snapshot and the World-owned text store
status: resolved
blocked_by: [6]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T19:10:11Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0004, 0018, 0033).

**What to build:** Snapshot and restore of a World, and the World-owned text store with generational handles and its sweep. Snapshot is an in-session and HMR tool only, never a save format.

**Acceptance criteria**
- [ ] Restoring a Snapshot at Frame N continues identically to an uninterrupted run (Equivalence Harness).
- [ ] Text store matches a naive reference model under random operation sequences.
- [ ] Stale text handles are detected after the sweep.
- [ ] Runs on CoreCLR, NativeAOT and Mono WASM.

## Answer

Merged into integration/engine-v1-build (f788cee). World Snapshot/Restore, World-owned TextStore (TextHandle/TextValue/TextSpan), reachability sweep at the Frame boundary, generator TextHandleOffsets and DNGECO006; Core suite 101 Cases on CoreCLR/NativeAOT/WASM including restore-equivalence under serial/shuffled/parallel executors and a model-based text-store test. Snapshot is World-level only; Resources/Events roots, Prediction Set write rejection of TextHandle, Entity cloning/replication of text and localised-reference kinds not done.
