---
kind: ticket
title: Skeletal animation, skinning, morph targets and IK
status: open
blocked_by: [24, 42]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15
---

## Question

Parent spec: `engine-architecture/spec` (ADR 0015).

**What to build:** The Animator, the Pose cache with Sockets, palette skinning, morph targets and IK.

**Acceptance criteria**
- [ ] Poses match a reference over a sample skeleton and clips.
- [ ] Skinned and morphed image tests match goldens on software adapters.
- [ ] IK solutions satisfy their constraints within named tolerances.
