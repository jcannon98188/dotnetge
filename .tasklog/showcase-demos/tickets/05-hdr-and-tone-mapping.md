---
kind: ticket
title: HDR and tone mapping
status: claimed
claimed_by: implementer-05
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-18T00:13:15Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` ticket 43.

**What to build:** 3D output is not tone mapped. Render the Mesh Renderer into an HDR target and resolve to the presentation target with a tone-mapping operator (ACES approximation or equivalent), with exposure as a Camera or post setting. Works on all three Backends and through the Graphics Service transient-texture pool.

**Acceptance criteria**
- [ ] A 3D scene renders in a floating-point target and is tone mapped on resolve; exposure is configurable.
- [ ] Image goldens on Vulkan, D3D12 and the browser canvas; the 2D path is unchanged.
- [ ] The HDR target comes from the transient-texture pool and is not reallocated per frame.
