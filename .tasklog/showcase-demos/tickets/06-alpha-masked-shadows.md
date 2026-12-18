---
kind: ticket
title: Alpha-masked shadows
status: resolved
blocked_by: [3]
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-18T02:07:31Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` tickets 24 and 43.

**What to build:** Alpha-masked Materials cast opaque shadows today. The shadow pass must sample the Material's base-colour alpha and discard below the cutoff, with its own pipeline variant.

**Acceptance criteria**
- [ ] A Material with alpha mask mode casts a shadow with the same cut-out shape as its surface.
- [ ] Opaque Materials keep the cheaper no-sample shadow pipeline.
- [ ] Image goldens on all three Backends; instancing (ticket 4) works with masked shadows if it has landed.

## Answer

Merged to integration/showcase-demos (implementer head 7bffec1, `build.cmd ci` exit 0 on it; merged with ticket 04 by branch merge/showcase-demos-04-06 head 284d103, `build.cmd ci` with DOTNETGE_REQUIRE_D3D12=1 exit 0 on that commit; integration merge eb54e3b). A submesh in alpha mask mode goes through a masked shadow pipeline whose fragment stage samples the base colour and discards below the cutoff, for plain and skinned meshes; opaque submeshes keep the depth-only pipeline with no fragment stage (picked per submesh, masked pipelines made lazily). Evidence: `MaskedShadowCases` read texels on Vulkan (checkerboard wall, cells behind opaque cells are shadowed at 89 grey, cells behind cut-out cells are as bright as open ground, opaque control scene shadows all four); four Null-backend Renderer3D Cases; EngineShaders.Tests accepts the masked WGSL for SPIR-V and DXIL; `masked-shadow.png` golden recorded on lavapipe, RTX 2060 SUPER on Vulkan within tolerance (27 texels over 3 steps, max 30), D3D12 on WARP within tolerance (21, max 33). Merge fixes: the masked shadow shader read the base colour sampler at binding 5 but ticket 07 moved it to binding 6 and added an `occlusion` vec4 to the Material uniform (a semantic conflict git did not flag; D3D12 failed CreateRenderPipeline HRESULT 0x80070057 and the Vulkan masked-shadow Cases failed; fixed); added the masked-with-instancing Cases ticket 06 could not write before ticket 04 landed: batched runs of 4 masked instances are one shadow draw binding the Material once, unbatched are separate draws, casters with different override materials stay separate (shown failing when the run check ignored the override material), masked and opaque runs in one frame are one draw each, and a `masked-shadow-instances` image scene shows batched equals unbatched pixel for pixel with 2 versus 4 shadow draws. ADR 0038 (amends ADRs 0010, 0028, 0035). Not verified: browser WebGPU masked shadows (the executor treats a sampled depth texture as float; ticket 08 owns that gap); the two image Cases for masked instancing were not shown failing against a deliberately broken run; no true red run against pre-change code for the image Cases (they were red only before golden and tolerances existed). Blended Materials still cast an opaque shadow. The shadow map fits the casters' bounding sphere only, so the test scene adds a post caster to widen it; fitting better is a follow-up.
