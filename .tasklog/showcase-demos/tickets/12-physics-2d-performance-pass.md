---
kind: ticket
title: Physics 2D performance pass
status: claimed
claimed_by: implementer-12
blocked_by: [1]
tags: [ready-for-agent, perf]
created: 2026-12-16
updated: 2026-12-18T02:09:27Z
---

## Question

Parent spec: `showcase-demos/spec`; uses the baseline from ticket 1.

**What to build:** A measured pass over `src/Physics2D` (DynamicTree, manifold and distance functions, contact and joint solvers). The port is checked against Box2D v3 with a near-zero tolerance, so every optimisation must keep results bit-exact, and the pass must say so for each change.

**Acceptance criteria**
- [ ] Each change reports before and after on the Physics 2D baseline scene, with noise quantified.
- [ ] All Box2D Oracle comparisons and Recordings pass without loosening tolerances or re-recording; any exception is recorded with its reason.
- [ ] Hot-path allocations stay at zero, asserted in a Case.
