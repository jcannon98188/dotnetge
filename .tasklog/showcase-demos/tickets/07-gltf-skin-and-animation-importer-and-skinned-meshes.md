---
kind: ticket
title: glTF skin and animation importer and skinned meshes
status: resolved
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-18T00:32:02Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` tickets 24, 43 and 44.

**What to build:** The glTF importer reads meshes and Materials but not skins or animation, and there is no root motion. Import skins (joints, inverse bind matrices, weights) and animation clips into baked assets, drive them through the Animation package, render skinned meshes with GPU skinning, and support root motion. Also honour glTF occlusion textures and sampler wrap modes, which are ignored today.

**Acceptance criteria**
- [ ] A skinned, animated glTF asset bakes and plays; a golden of a posed frame matches on all three Backends.
- [ ] Animation clips sample deterministically and are covered by Snapshot and hash Cases.
- [ ] Root motion is extracted and applied to a Body or Transform in a Case.
- [ ] Occlusion textures and sampler wrap modes are applied and covered by a Case.
- [ ] Skinned meshes work with instancing or are documented as not batched.

## Answer

Merged to integration/showcase-demos (merge dd575a1 of implementer head b3f396a; `build.cmd ci` with DOTNETGE_REQUIRE_D3D12=1 exited 0 on b3f396a, which had integration merged in up to ticket 03; CI on the combined tip with tickets 01, 02, 03 and 07 is run separately). AC1 partly: a glTF with a skin and an animation is imported, baked, loaded, posed at three times and drawn as three instances; the golden was recorded on Vulkan (Mesa lavapipe) and D3D12 on WARP matches it texel for texel; closed-form probe Cases pass and were checked by mutation. Not run: browser WebGPU (ticket 08 owns 3D there, no WebGPU image lane exists), hardware Vulkan, any D3D12 adapter other than WARP. AC2 done: ClipDeterminismCases hold baked clips to a Snapshot and hash and poses to the same values every run. AC3 done: RootMotionCases check extracted root motion against matrix algebra and that applying it to an Entity draws the same skin as the original pose. AC4 done: occlusion textures and per-material wrap modes applied; probe Cases from glTF-defined texel values; the pbr-materials golden was recorded on lavapipe and D3D12 on WARP is within 4 channel steps, checked by mutation. AC5 done: skinned meshes are documented as not batched or instanced (ADR, Renderer3D README, docs/engine/rendering.md) and a Case checks two instances of one skinned mesh are two draws with a palette block each over one shared skin bind group. ADR 0036 (renumbered from 0035 which ticket 03 took): the sampler belongs to the material; occlusion scales ambient light only; root motion is chosen at import and never applied automatically (ADR 0028); the material format is now version 2 and refuses version 1, so content must be baked again; an image used for incompatible purposes is a build error. After merging integration, MeshRenderer pipelines come from its LitPipeline and ShadowPipeline with samplers per wrap pair; Renderer3D Case count 62. Not verified: goldens exist only from lavapipe on Vulkan. No timings taken. Follow-ups: ticket 08 should add a WebGPU lane for the skinned-gltf and pbr-materials scenes; instanced skinning would be a new Renderer.
