---
kind: ticket
title: Particles
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [21]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T10:16:12Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0014, 0020).

**What to build:** The particles package: Emitter Definitions, the GPU particle pool with the uber compute kernel, and a test-only readback hook compiled out of Release builds.

**Acceptance criteria**
- [ ] Slot-by-slot comparison against the reference simulator: alive counts and completion Frames exactly, floats within named tolerances.
- [ ] The readback hook is absent from Release builds.
