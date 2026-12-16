---
kind: ticket
title: 3D Renderer
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [21, 23]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T09:03:37Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0010, 0011).

**What to build:** glTF import, meshes and materials, a forward PBR pipeline and shadows.

**Acceptance criteria**
- [ ] A glTF sample model imports and renders; image tests on software adapters match goldens within named tolerances.
- [ ] Renderer logic on the null Backend is tested by its recorded command stream.
- [ ] Shadowed and unshadowed scenes each have a golden.
