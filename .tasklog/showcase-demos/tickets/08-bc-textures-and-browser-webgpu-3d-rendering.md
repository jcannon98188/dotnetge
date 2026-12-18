---
kind: ticket
title: BC textures and browser WebGPU 3D rendering
status: resolved
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-18T02:43:13Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` tickets 24, 43 and 58.

**What to build:** BC-compressed textures and 3D rendering in the browser WebGPU Backend were not rendered or verified. Sample BC textures on Vulkan, D3D12 and WebGPU (with the browser feature checks and a fallback), and render the Mesh Renderer in the browser canvas through the Launcher, including `float32-filterable` handling.

**Acceptance criteria**
- [ ] BC1/BC3/BC5/BC7 textures sample correctly on all three Backends, with image goldens.
- [ ] Where the browser lacks BC support, assets fall back to an uncompressed or other format, covered by a Case.
- [ ] The browser canvas renders a lit, shadowed 3D scene through the Launcher and matches a golden within tolerance.
- [ ] Goldens recorded on more than SwiftShader, or the gap is recorded as unverified.

## Answer

Merged to integration/showcase-demos (implementer head 0e6be3a, `build.cmd ci` exit 0 on it; merged with tickets 04/05/06 by branch merge/showcase-demos-04-06 head 5847133, `build.cmd ci` with DOTNETGE_REQUIRE_D3D12=1 exit 0 on that commit; integration merge 3a3d616). BC1/BC3/BC5/BC7 sample correctly: ten new Cases in `BlockTextureCases.cs` (four hand-worked probes plus a `bc-textures` golden per Backend) pass on the RTX 2060 SUPER (Vulkan) and WARP (D3D12), and swapping BC5's channels made them fail; BC runs through the Rhi.WebGpu conformance Cases (84, now 87 after merges) and executor Cases in node and Chromium. A sampled-texture binding now declares `TextureSampleType`; the 3D shadow map uses UnfilterableFloat, so the browser needs no float32-filterable. `TextureLoader` and `SpriteAtlasLoader` upload blocks where the Device has the Feature and decode to RGBA8, RG8 or R8 where it has not (95 Graphics Cases check every level against an independent reference decoder); the browser Canvas Launcher bakes its atlas as BC7 with the Feature optional, and a new Case (Canvas 11 of 11, worker and same-thread) checks the Device's `bc=` title fact equals the adapter report. The shadowed canvas golden matches with the BC7 atlas. ADR 0040: BC is an optional Feature with decode fallback (supersedes the part of ADR 0022/0023 that required it); a BC atlas needs padding 0 (a default gutter put one 4x4 block across two images, 2399 pixels off); the Tilemap loader stays uncompressed. Also fixed in the Canvas scene only: the first Particle spawn lost to PipelineNotReady. Not done: the WebGPU lane for the skinned-gltf and pbr-materials goldens that ticket 07 left to this ticket; there is still no WebGPU image lane for the 3D scenes and no 3D scene runs in a browser except the Canvas golden (SwiftShader only). Not verified: lavapipe (not installed on the machine; the `bc-textures` golden was recorded on the RTX 2060 SUPER and agrees on WARP), real-GPU Chromium, the decoded browser path on an adapter lacking BC (SwiftShader has BC, covered only by Graphics Cases), and a standalone `cases --hosts wasm` run in isolation after the Oracles were fetched (the full CI passed). BC6H has no RHI format and a texture baked as BC6H is refused with a message; the decoder reads BC7 mode 6 only. Follow-up: ParticleRenderer itself still loses a burst spawned before a browser has made its pipelines (only the Canvas scene waits); add the WebGPU lane for the 3D image scenes before the 3D stress demo claims browser 3D.
