---
kind: ticket
title: "RHI render state: cull mode, depth bias, depth write"
status: resolved
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-17T23:35:57Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` tickets 24 and 43.

**What to build:** The RHI has no cull mode, depth bias or depth-write control. Add them to the pipeline description and implement them on the Vulkan, D3D12 and browser WebGPU Backends, with Shader Compiler and Command Stream support as needed. Use them in the Mesh Renderer (back-face culling, shadow depth bias).

**Acceptance criteria**
- [ ] Pipeline state exposes cull mode (none, front, back), front-face winding, depth bias (constant, slope, clamp) and depth-write enable.
- [ ] All three Backends honour them, each with a result test against the Oracle or a read-back image.
- [ ] The Mesh Renderer culls back faces and shadow maps use depth bias; existing goldens are re-recorded only where the change is intended, with the reason recorded.

## Answer

Merged to integration/showcase-demos as e38bfab; `build.cmd ci` with DOTNETGE_REQUIRE_D3D12=1 exit 0 on that exact commit. RenderPipelineDescriptor gained CullMode, FrontFace, DepthBias(Constant, SlopeScale, Clamp) and DepthWriteEnabled with WebGPU semantics and no-change defaults; DeviceValidation rejects bad enums, non-finite slope/clamp and bias on non-triangle topology; the Command Stream record carries the fields. Vulkan, D3D12, browser WebGPU executor and Null Backend honour them: six new RenderStateCases (cull/winding matrix, depth write, constant bias, slope bias, clamp, validation), Vulkan 78/78, D3D12 78/78, WebGPU Chromium 78/78, executor 57/57; forcing Vulkan to ignore the state made them fail. Mesh Renderer lit pipelines cull back faces, double-sided materials get lazily created non-culling pipelines (plain and skinned); the shadow map is now a depth-only Depth32Float pass with hardware depth bias (ShadowShader has no fragment stage). No golden re-recorded; all 93 image Cases pass unchanged. ADR 0035 records decisions (bias in the pipeline, compare stays `less`, Vulkan requires depthBiasClamp, shader shadow offsets kept beside hardware bias). Not verified: a shadow-casting scene in the browser Backend (the executor maps every sampled texture to sample type float, which a depth texture does not satisfy; the RHI has no binding sample type); which adapter CI image Cases used. Follow-ups: sample type on RHI bindings; mirrored (negative-determinant) transforms reverse winding so culling is wrong for them; blended draws still write depth.
