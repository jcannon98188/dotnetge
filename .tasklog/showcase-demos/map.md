---
kind: map
title: "Showcase demos: 2D and 3D stress samples"
status: open
created: 2026-12-16
updated: 2026-12-16
---

## Destination

Two sample projects that show off the engine: a 2D stress demo (very many sprites and particles) and a 3D stress demo (as much 3D rendering as the engine can carry), each with a measured, honestly reported frame-time target on real hardware. Engine gaps that would undersell them are closed first, and a performance baseline is recorded before any optimisation pass. Builds on the finished engine-v1-build effort.

## Notes

## Decisions so far

- [Service, Resource and Event injection into Systems](tickets/15-service-resource-and-event-injection-into-systems.md): Systems take Services, Resources and Events by generated injection (ADR 0034).
- [RHI render state: cull mode, depth bias, depth write](tickets/03-rhi-render-state-cull-mode-depth-bias-depth-write.md): Pipelines carry cull mode, front face, depth bias and depth write on all Backends; Mesh Renderer culls back faces and uses a hardware-biased depth-only shadow pass (ADR 0035).
- [Particles and Debug UI through the Launcher](tickets/02-particles-and-debug-ui-through-the-launcher.md): Particles and the Debug UI render through the Launcher on desktop and browser with pixel/golden checks; ParticleSystems still loses its first spawn on WebGPU (follow-up).
- [Performance baseline and frame-time harness](tickets/01-performance-baseline-and-frame-time-harness.md): Frame-time harness and stored baseline for five scenes at three entity counts with hardware identity, allocation budgets that fail Cases, and quantified noise; baseline was taken on a loaded machine.
- [glTF skin and animation importer and skinned meshes](tickets/07-gltf-skin-and-animation-importer-and-skinned-meshes.md): glTF skins and animations import, bake, pose deterministically and draw as skinned meshes (one draw per instance); materials own samplers and occlusion (ADR 0036, material format v2).
- [Text layout benchmark](tickets/09-text-layout-benchmark.md): Text layout benchmark with three scenes reporting time and allocation per layout, nightly time and allocation thresholds; left-to-right Latin only.
- [3D instancing](tickets/04-3d-instancing.md): Identical mesh instances draw as one instanced draw per run in lit and shadow passes with no new RHI surface; golden, draw-count and batched-equals-unbatched checks (ADR 0037).
- [Alpha-masked shadows](tickets/06-alpha-masked-shadows.md): Alpha-masked Materials cast cut-out shadows through a lazily made masked shadow pipeline, working with instancing and skinning (ADR 0038); browser WebGPU not verified.
- [HDR and tone mapping](tickets/05-hdr-and-tone-mapping.md): Camera lights into a pooled Rgba16Float target and an ACES tone-map resolve with configurable exposure writes the presentation target (ADR 0039); frame baseline predates it.
- [BC textures and browser WebGPU 3D rendering](tickets/08-bc-textures-and-browser-webgpu-3d-rendering.md): BC1/3/5/7 textures with decode fallback and per-binding sample types make browser 3D rendering work (ADR 0040); no WebGPU image lane for the 3D scenes yet.
- [Physics 2D performance pass](tickets/12-physics-2d-performance-pass.md): Physics 2D step no longer builds an unused contact list and skips sorting already-sorted lists, bit-exact; speed-up not resolvable above machine noise, allocation lumps are pool growth and remain.
- [ECS core performance pass](tickets/10-ecs-core-performance-pass.md): ECS structural churn no longer allocates or clears chunks (spare chunk plus zero free list, ADR 0041): the replace-entities scene runs 2 to 2.5 times faster with 0 B per frame; iteration left alone.
- [Renderer performance pass](tickets/11-renderer-performance-pass.md): Renderer pass: batchers 13% (2D) and 14-19% (3D) faster, D3D12 fence-wait tail gone (p99 23 ms to 0.18 ms); WebGPU replay cost unmeasured
- [Physics 2D profile and pool pre-sizing](tickets/17-physics-2d-profile-and-pool-pre-sizing.md): Physics 2D: per-phase profile recorded; pools pre-sized so a step allocates 0 B at 250/1,000/4,000 bodies; no measurable speed-up, Box2D comparison unmeasured
- [D3D12 per-draw allocation](tickets/16-d3d12-per-draw-allocation.md): D3D12 Backend per-Frame allocation cut by about 3.9x (meshes 7.5 KB to 1.9 KB, below Vulkan); pooled command storage (ADR 0042); no frame-time change claimed
- [Sprite batcher CPU cost](tickets/18-sprite-batcher-cpu-cost.md): Sprite batcher about 2.1x faster (50,000 sprites 7.4 to 3.4 ms, 10,000 1.19 to 0.55 ms); 10,000 aim met, 50,000 aim (3 ms) narrowly missed; radix sort, one-copy staging, cached vectorised cull (ADR 0043)
- [Make the D3D12 fence pacing test deterministic](tickets/19-make-the-d3d12-fence-pacing-test-deterministic.md): FencePacingTests made deterministic through an internal SpinsBeforeBlocking seam; passes 30 of 30 under load where the old Case failed 10 of 10; fails when the sleep returns
- [3D stress demo](tickets/14-3d-stress-demo.md): 3D stress demo: level 5 (16,000 instances, 192 characters) holds 60 Hz on Vulkan and D3D12; breaks at 24,000 (Vulkan) and 32,000 (D3D12); browser verified on SwiftShader only
- [Vulkan tests crash natively under load](tickets/20-vulkan-tests-crash-natively-under-load.md): Vulkan native crash fixed: the first Vulkan instance is kept alive for the process (ADR 0046); crash was 12-13 of 30 under load, now 0 of 30; present on main; driver cause inferred, not shown
- [2D stress demo](tickets/13-2d-stress-demo.md): 2D stress demo: ladder of 10 steps (2,000 to 200,000 sprites) with a budget counter; target 50,000 sprites, 32,768 particles, 1,000 bodies at 16.7 ms; browser and Linux unverified on real hardware (ADR 0045)

## Not yet specified

## Out of scope
