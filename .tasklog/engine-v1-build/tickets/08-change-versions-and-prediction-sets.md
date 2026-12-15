---
kind: ticket
title: Change Versions and Prediction Sets
status: resolved
blocked_by: [6]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T19:29:03Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0003, 0005).

**What to build:** Change Version stamps on columns, the `Changed` filter, Exclusive Systems over a sub-schedule, and the rewind ring used for prediction.

**Acceptance criteria**
- [ ] `Changed` filters match a naive reference model under random write sequences.
- [ ] An Exclusive System re-simulates a sub-schedule over a rewound ring and produces the same result as the original run.
- [ ] Equivalence Harness shows serial and parallel agree with change tracking on.

## Answer

Merged into integration/engine-v1-build (f6974a1). Per-column change versions with Changed filters checked against a naive model, Prediction Sets via Exclusive System re-simulation over a rewound ring (write queries restricted to Predicted archetypes, Command Buffers discarded), serial/parallel equivalence extended to versions and stamps; Core 119 Cases on all runtimes. Restore stamps all chunks with one structural version (Snapshot carries no stamps). Rewind ring is keyed by Entity handle, not Network Id (networking package). Tests were written after implementation.
