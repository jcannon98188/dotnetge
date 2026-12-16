---
kind: ticket
title: 2D tilemaps and lighting
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [12, 21]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T10:01:23Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0010, 0020).

**What to build:** Tiled map import, orthogonal, isometric and hex tilemaps, the 2D light hull builder and shader-based 2D lighting.

**Acceptance criteria**
- [ ] A Tiled map in each projection imports and renders; image tests match goldens within named tolerances.
- [ ] Hull builder output matches a reference on random polygon inputs.
- [ ] Lit scene image test matches its golden.
