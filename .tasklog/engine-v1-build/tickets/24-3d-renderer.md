---
kind: ticket
title: 3D Renderer
status: resolved
blocked_by: [21, 23]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T11:03:48Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0010, 0011).

**What to build:** glTF import, meshes and materials, a forward PBR pipeline and shadows.

**Acceptance criteria**
- [ ] A glTF sample model imports and renders; image tests on software adapters match goldens within named tolerances.
- [ ] Renderer logic on the null Backend is tested by its recorded command stream.
- [ ] Shadowed and unshadowed scenes each have a golden.

## Answer

Implemented on integration/engine-v1-build, merged as b32ba1f plus fix b0a21bb (the merge dropped `using System.Linq;` from `tests/DotNetGE.Images.Cases.Host/Program.cs`). Full `.\build.cmd ci` on the merged tip exited 0. 3D Renderer: glTF import to sub-assets, graphics runtime loaders, PBR shader, a Render System, a shadow-mapped scene. Renderer3D has 34 Cases on CoreCLR, NativeAOT and Mono WASM; Images.Vulkan has 33 Cases including 6 new PBR goldens (`pbr.png`, `pbr-shadow.png`) recorded on lavapipe and also passing on the RTX 2060 SUPER. The change fragment is `changes/0024-3d-renderer.md`, kind `spi`.

Limits and carry-over:
- The RHI has no cull mode, depth bias or depth-write control, so the shader culls back faces and biases the shadow itself. Blended draws write depth.
- Alpha-masked meshes cast opaque shadows.
- The glTF occlusion texture and sampler wrap modes are ignored. There is no tone mapping or instancing.
- Block-compressed textures and the browser WebGPU path were not rendered. Wasm only ran the null-Backend Cases.
- Golden tolerances are named with reasons, but not tightened to a measured figure.
- The browser lane skipped on this machine (no wasm-tools workload).
