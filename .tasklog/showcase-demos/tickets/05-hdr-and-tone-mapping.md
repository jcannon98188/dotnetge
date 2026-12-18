---
kind: ticket
title: HDR and tone mapping
status: resolved
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-18T02:43:07Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` ticket 43.

**What to build:** 3D output is not tone mapped. Render the Mesh Renderer into an HDR target and resolve to the presentation target with a tone-mapping operator (ACES approximation or equivalent), with exposure as a Camera or post setting. Works on all three Backends and through the Graphics Service transient-texture pool.

**Acceptance criteria**
- [ ] A 3D scene renders in a floating-point target and is tone mapped on resolve; exposure is configurable.
- [ ] Image goldens on Vulkan, D3D12 and the browser canvas; the 2D path is unchanged.
- [ ] The HDR target comes from the transient-texture pool and is not reallocated per frame.

## Answer

Merged to integration/showcase-demos (implementer head bc9b84f, `build.cmd ci` exit 0 on it; merged with tickets 04/06/08 by branch merge/showcase-demos-04-06 head 5847133, `build.cmd ci` with DOTNETGE_REQUIRE_D3D12=1 exit 0 on that commit; integration merge 3a3d616). A camera with draws lights into a pooled Rgba16Float target, then a resolve pass applies exposure and an ACES curve into the presentation target; `Camera.ExposureStops` sets exposure, tone mapping ships as `EngineShader.ToneMap`; the HDR target is rented once per frame at presentation size from the transient-texture pool and returned (a Case asserts target, bind group and buffer are made once). Evidence: new Renderer3D Cases for pipeline formats, resolve blend and exposure as 2^stops; a hand-worked `ToneMapOracle` backing the image probes; a `pbr-exposure` scene; goldens `pbr`, `pbr-shadow`, `pbr-exposure`, `skinned`, `skinned-shadow`, `pbr-materials`, `skinned-gltf` recorded on Mesa lavapipe under WSL, all Images Cases pass on the RTX 2060 SUPER (Vulkan) and D3D12 on WARP, 2D Cases unchanged; probes of tickets 07 moved onto ToneMapOracle, no tolerance loosened. At merge, instancing.png and masked-shadow.png (tickets 04, 06) had to be re-recorded on lavapipe because they now are tone mapped (99.99 and 32 percent of texels differed); their closed-form probes moved onto ToneMapOracle (wall stored value (118,39,39) became (141,26,26); shadowed ground 89 became 99); the 247-texel difference figure in the instancing tolerance reason predates tone mapping and was not re-measured. ADR 0039 (resolve un-premultiplies by coverage, exposure and ACES per channel, re-premultiplies; the camera clear colour is not tone mapped; `MeshRenderStats.Passes` counts the resolve pass; the MeshRenderer constructor takes the tone-map shader after the shadow shader, a breaking change for callers, frame-bench and ticket 07 scenes updated). Case counts after the merges: Renderer3D 86, Images 126 (windows 40, linux 93, hardware 126). Not verified: the Linux CI lane did not run (the Linux floor comes from a WSL lavapipe run where two Tint-oracle Cases failed only because the copied tree held a Windows binary); the browser WebGPU canvas was checked with Chromium on SwiftShader only; the frame-time baseline (`eng/frame-baseline.json`, `docs/engine/performance.md`) was NOT re-recorded after the extra resolve pass, so its mesh numbers predate tone mapping. Follow-ups: re-record the frame baseline; the per-draw D3D12 allocation already flagged in the baseline.
