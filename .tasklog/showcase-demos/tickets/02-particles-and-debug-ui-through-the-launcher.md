---
kind: ticket
title: Particles and Debug UI through the Launcher
status: claimed
claimed_by: implementer-02
tags: [ready-for-agent, gap]
created: 2026-12-16
updated: 2026-12-17T22:39:42Z
---

## Question

Parent spec: `showcase-demos/spec`; carry-over from `engine-v1-build` ticket 56.

**What to build:** The Particles Renderer and the Debug UI Renderer are not wired into the Launcher, and the Particle image Cases still draw directly on the Device. Wire both through the Graphics Service so a published game presents particles and the debug UI in the window, and move the Particle image Cases onto the same path. Verify 2D pixels through the Launcher with baked assets, which ticket 56 could not.

**Acceptance criteria**
- [ ] A particle emitter in the sample game is visible in the presented window on Vulkan and D3D12, and in the browser canvas.
- [ ] The Debug UI renders through the Launcher on all three Backends.
- [ ] Particle image Cases run through the Graphics Service, not directly on the Device.
- [ ] 2D pixels through the Launcher are read back and compared against a golden.
