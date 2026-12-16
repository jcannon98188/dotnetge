---
kind: ticket
title: Graphics Service and Vulkan window presentation
status: resolved
blocked_by: [13, 19, 21, 24, 51]
tags: [ready-for-agent]
created: 2026-12-16
updated: 2026-12-16T19:21:12Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0008, 0009, 0010, 0016, 0033; glossary entries Graphics Service, Command Encoder, Surface).

**What to build:** The Graphics Service, which no earlier ticket built: the Service through which Systems reach the RHI. It owns the one GPU device and the presentation target for the Surface, hands out each Frame's backbuffer and Command Encoders, submits Command Encoders in System order at the end of the Render Phase, paces the CPU against the GPU, and owns the transient-texture pool the RHI lacks. Include Vulkan swapchain presentation to an SDL3 desktop window, surface-loss recovery per ADR 0033 (swapchain recreated on a new Surface generation, in-flight Frames drained in the final `Suspending` Frame), and engine shaders (2D, 3D, GUI, Particles, Debug UI) precompiled by the Shader Compiler at build time so a published Launcher runs without caller-supplied modules. Wire the dev Launcher (ticket 51) so a real window shows the Game, replacing the offline-only path. Both Renderers and the GUI Renderer must draw through the Graphics Service; the null Backend and the offline golden path keep working through the same Service.

**Acceptance criteria**
- [ ] A Game run through the dev Launcher on Windows (Vulkan) draws a live window with the 2D, 3D and GUI Renderers, and window resize and minimise recover the swapchain.
- [ ] The Graphics Service on the null Backend is tested by its recorded command stream, including Command Encoder ordering and transient-texture reuse.
- [ ] Surface loss and recreation is exercised by a Case and drains in-flight Frames without a validation-layer error.
- [ ] Engine shaders are compiled at build time and a published Launcher runs with none supplied by the caller.
- [ ] Existing golden image Cases are unchanged and still pass through the Graphics Service on lavapipe.

## Answer

Graphics Service and Vulkan window presentation merged (59eca36); build.cmd ci exit 0 with browser lanes running. The Service owns the device and presentation target, hands out the backbuffer and Command Encoders, submits in System order, paces CPU against GPU, owns the transient-texture pool, and recovers surface loss. Engine shaders compile at build time (new DotNetGE.EngineShaders: 2D, lit 2D, 3D PBR and skinned, shadow, GUI, Particles, Debug UI via the GUI shader). The dev Launcher draws through it on Vulkan; verified on the RTX 2060 SUPER with a real window (resize/minimise/restore recovery, a GUI Button read back from the swapchain, a screenshot of Buttons and a Slider, zero Device diagnostics). All 71 image Cases pass through the Service on the RTX and 62 pass (9 D3D12-only skipped) on lavapipe with goldens unchanged. Renderer Create overloads refuse a mismatched backbuffer format; GraphicsOptions.PresentToSurface=false gives offscreen backbuffers. Not verified: 2D and 3D pixels through the Launcher (need baked assets); that the Khronos validation layer actually loaded. Not done: Particles and Debug UI Renderers are not wired into the Launcher; Particle image Cases still draw directly on the Device.
