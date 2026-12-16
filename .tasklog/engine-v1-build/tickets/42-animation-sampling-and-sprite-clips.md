---
kind: ticket
title: Animation sampling and Sprite Clips
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [12, 21]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T09:05:55Z
---

## Question

Parent spec: `engine-architecture/spec` (ADR 0015).

**What to build:** The shared animation sampling library, Sprite Clips and baked Animation Events.

**Acceptance criteria**
- [ ] Sampling matches a reference for random curves and times.
- [ ] A Sprite Clip plays in a headless Game with Animation Events firing on the expected Frames.
