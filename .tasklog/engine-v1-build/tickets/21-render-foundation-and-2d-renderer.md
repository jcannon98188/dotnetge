---
kind: ticket
title: Render foundation and 2D Renderer
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [11, 20]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T05:25:57Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0010, 0011, 0020).

**What to build:** The render foundation (Transform family with interpolation between Fixed Updates, a camera) and the 2D Renderer: sprite batcher, PNG import and the atlas packer.

**Acceptance criteria**
- [ ] Image tests on software adapters match goldens within named tolerances for a sprite scene.
- [ ] Renderer logic on the null Backend is tested by its recorded command stream.
- [ ] Transform interpolation matches a reference for random inputs.
