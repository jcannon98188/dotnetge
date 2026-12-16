---
kind: ticket
title: Physics3D
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [3, 8]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T05:11:59Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0019, 0020).

**What to build:** The managed 3D physics package with scalar-identical SIMD and the character controller.

**Acceptance criteria**
- [ ] Results stay within named tolerances of Jolt (recorded outputs, drift-checked).
- [ ] SIMD paths are identical to scalar, including on arm64.
- [ ] The character controller passes scripted movement scenarios.
