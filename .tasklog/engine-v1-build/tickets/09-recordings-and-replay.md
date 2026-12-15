---
kind: ticket
title: Recordings and replay
status: open
blocked_by: [7]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0016, 0020).

**What to build:** The recorder (stripped from Release builds), the append-only Recording format (start state, Frame Requests and Input Batches, optional expected Platform Commands and World-hash checkpoints), replay on the headless layer over the null Backend's virtual clock, and a committed Recording corpus with a size budget.

**Acceptance criteria**
- [ ] A recorded headless session replays with matching World-hash checkpoints.
- [ ] A Recording from an older record-type version still replays.
- [ ] The recorder is absent from Release builds.
- [ ] A corpus of Recordings runs as committed regression tests.
