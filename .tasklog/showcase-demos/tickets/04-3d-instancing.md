---
kind: ticket
title: 3D instancing
status: resolved
blocked_by: [3]
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-18T02:07:27Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` tickets 24 and 43.

**What to build:** The Mesh Renderer issues a draw per mesh instance. Add instanced drawing: batch instances sharing a mesh and Material into one draw with a per-instance data buffer, across the RHI and all three Backends, including the shadow pass.

**Acceptance criteria**
- [ ] The RHI exposes instanced indexed draws; every Backend implements them with a result test.
- [ ] The Mesh Renderer batches identical mesh and Material instances, including in the shadow pass, and falls back to single draws where batching is impossible.
- [ ] Image goldens for a 10,000-instance scene match between batched and unbatched rendering within the recorded tolerance.
- [ ] Draw-call count for the scene is asserted in a Case, so a batching regression fails.

## Answer

Merged to integration/showcase-demos (implementer head c8616dd, `build.cmd ci` exit 0 on it; merged with ticket 06 by branch merge/showcase-demos-04-06 head 284d103, `build.cmd ci` with DOTNETGE_REQUIRE_D3D12=1 exit 0 on that commit; integration merge eb54e3b). Identical instances of one mesh and override material are drawn by one instanced DrawIndexed per run, in the lit and shadow passes, by permuting object slots; no new RHI surface was needed because DrawIndexed already took an instance count and first instance. Blended draws, deformed meshes and frames over 2^21 candidates stay single draws; `InstancingEnabled` turns batching off; `MeshRenderStats` gained Instances and ShadowInstances; within a material opaque draws are ordered by group. Evidence: three RHI InstanceCases (D3D12 and Vulkan 81/81, Null stream, Node executor 58/58); eleven new Renderer3D Cases; an `instancing` image scene (10,000 instances) with a golden recorded on Mesa llvmpipe in WSL, where batched equals the golden and unbatched equals batched on both llvmpipe and the RTX 2060 SUPER (RTX differs from the llvmpipe golden in 247 of 160000 texels by more than 3 steps, max 47; tolerances in tolerances.json with reasons). Draw calls asserted: 2 camera and 2 shadow draws for 10,000 instances on the null Backend, 4 camera and 3 shadow draws in the Vulkan scene, 10,000 draws unbatched. ADR 0037. Not fully met: the RHI InstanceCases pin behaviour that already existed and were not shown to fail with D3D12 first-instance handling broken. Not verified: a batched scene in the real browser Backend (only the executor drawIndexed call is pinned); adapters other than llvmpipe, RTX 2060 SUPER and WARP. Follow-ups: batch deformed meshes; indirect draws and GPU culling; verify batching in the browser.
