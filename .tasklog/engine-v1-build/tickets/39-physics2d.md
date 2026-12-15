---
kind: ticket
title: Physics2D
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [3, 8]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T19:34:40Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0019, 0020).

**What to build:** The managed 2D physics package: a derived Physics Scene, one step per Fixed Update inside the Prediction Set.

**Acceptance criteria**
- [ ] Manifolds and step results stay within named tolerances of Box2D v3 (recorded outputs, drift-checked).
- [ ] Snapshot restore continues within the first-step tolerance.
- [ ] Scalar and SIMD paths agree.
