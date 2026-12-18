---
kind: ticket
title: BC textures and browser WebGPU 3D rendering
status: claimed
claimed_by: implementer-08
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-18T00:32:47Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` tickets 24, 43 and 58.

**What to build:** BC-compressed textures and 3D rendering in the browser WebGPU Backend were not rendered or verified. Sample BC textures on Vulkan, D3D12 and WebGPU (with the browser feature checks and a fallback), and render the Mesh Renderer in the browser canvas through the Launcher, including `float32-filterable` handling.

**Acceptance criteria**
- [ ] BC1/BC3/BC5/BC7 textures sample correctly on all three Backends, with image goldens.
- [ ] Where the browser lacks BC support, assets fall back to an uncompressed or other format, covered by a Case.
- [ ] The browser canvas renders a lit, shadowed 3D scene through the Launcher and matches a golden within tolerance.
- [ ] Goldens recorded on more than SwiftShader, or the gap is recorded as unverified.
