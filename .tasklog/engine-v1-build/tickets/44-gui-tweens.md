---
kind: ticket
title: GUI tweens
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [36, 42]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T10:46:28Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0012, 0015).

**What to build:** Unscaled-time GUI tweens built on the shared sampling library.

**Acceptance criteria**
- [ ] Tweens advance on unscaled time and are unaffected by game time scaling.
- [ ] Tween values match a reference over random curves.
