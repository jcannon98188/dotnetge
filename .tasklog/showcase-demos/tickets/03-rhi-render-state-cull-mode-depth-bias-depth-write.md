---
kind: ticket
title: "RHI render state: cull mode, depth bias, depth write"
status: claimed
claimed_by: implementer-03
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-17T22:39:43Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` tickets 24 and 43.

**What to build:** The RHI has no cull mode, depth bias or depth-write control. Add them to the pipeline description and implement them on the Vulkan, D3D12 and browser WebGPU Backends, with Shader Compiler and Command Stream support as needed. Use them in the Mesh Renderer (back-face culling, shadow depth bias).

**Acceptance criteria**
- [ ] Pipeline state exposes cull mode (none, front, back), front-face winding, depth bias (constant, slope, clamp) and depth-write enable.
- [ ] All three Backends honour them, each with a result test against the Oracle or a read-back image.
- [ ] The Mesh Renderer culls back faces and shadow maps use depth bias; existing goldens are re-recorded only where the change is intended, with the reason recorded.
