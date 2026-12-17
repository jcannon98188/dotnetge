---
kind: ticket
title: Particles and Debug UI through the Launcher
status: resolved
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-17T23:55:17Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` ticket 56.

**What to build:** The Particles Renderer and the Debug UI Renderer are not wired into the Launcher, and the Particle image Cases still draw directly on the Device. Wire both through the Graphics Service so a published game presents particles and the debug UI in the window, and move the Particle image Cases onto the same path. Verify 2D pixels through the Launcher with baked assets, which ticket 56 could not.

**Acceptance criteria**
- [ ] A particle emitter in the sample game is visible in the presented window on Vulkan and D3D12, and in the browser canvas.
- [ ] The Debug UI renders through the Launcher on all three Backends.
- [ ] Particle image Cases run through the Graphics Service, not directly on the Device.
- [ ] 2D pixels through the Launcher are read back and compared against a golden.

## Answer

Merged to integration/showcase-demos (merge 4510ffb of implementer head dcfc53f; the implementer's full `build.cmd ci` with DOTNETGE_REQUIRE_D3D12=1 exited 0 on dcfc53f before the merge with ticket 03; a CI run on the merged tip is recorded separately). A particle Emitter and the Debug UI now render through the Launcher: LauncherPixelsTests run the dev launcher in a hidden window on Vulkan and D3D12, read the backbuffer back and see the Emitter's colour and the Debug UI window rectangle; the browser Canvas golden contains the particle burst (worker and same-thread) and the Debug UI window. ParticleRig image Cases now go through a GraphicsService Frame on an offscreen backbuffer (8 ParticleCases pass on Vulkan and D3D12; no test fails without that change, it is verified by structure). A 2D sprite golden (`launcher-sprites.png`, named tolerances in tests/DotNetGE.Tools.DevLauncher.Tests/tolerances.json) passes on Vulkan and D3D12. Finding: on WebGPU pipelines are made asynchronously, so a Particle step recorded before the Kernel pipeline is ready is refused and the first spawn is lost; the Canvas scene retries on PipelineNotReady via a DeviceOptions.DiagnosticSink, but the engine's ParticleSystems has the same gap and was not changed (needs a readiness query on Device or ParticleRenderer). Other: one particle step per drawn Frame; EngineRendering.TryCreate takes a graphicsOptions parameter; the Release browser Canvas compiles DebugUi source with DOTNETGE_DEBUGUI defined. Not verified: no real GPU adapter (lavapipe, WARP, SwiftShader only), no mutation check on the Canvas, headless Chromium only, no timings. Follow-up: make ParticleSystems robust to a pipeline that is not ready.
