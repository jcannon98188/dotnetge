---
kind: ticket
title: Change Versions and Prediction Sets
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [6]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T18:44:41Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0003, 0005).

**What to build:** Change Version stamps on columns, the `Changed` filter, Exclusive Systems over a sub-schedule, and the rewind ring used for prediction.

**Acceptance criteria**
- [ ] `Changed` filters match a naive reference model under random write sequences.
- [ ] An Exclusive System re-simulates a sub-schedule over a rewound ring and produces the same result as the original run.
- [ ] Equivalence Harness shows serial and parallel agree with change tracking on.
