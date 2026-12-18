---
kind: ticket
title: 3D stress demo
status: claimed
claimed_by: implementer-14
blocked_by: [1, 4, 5, 6, 7, 8, 11, 16]
tags: [ready-for-agent, demo]
created: 2026-12-16
updated: 2026-12-18T07:45:25Z
---

## Question

Parent spec: `showcase-demos/spec`; a sample project beside CrateDash under `samples/`.

**What to build:** A sample game that pushes the 3D renderer as far as it goes: thousands of instanced, shadowed, lit meshes, a crowd of skinned animated characters, alpha-masked foliage, BC-compressed textures and tone-mapped HDR output, running live in a window on Vulkan and D3D12 and in the browser, with an on-screen counter for instance count, draw calls and frame time. Ships through the same release pipeline and Launcher as CrateDash.

**Acceptance criteria**
- [ ] A target is set from the baseline and recorded here (instances, characters and draw calls at a stated frame time on stated hardware), and the demo reports the measured result against it, met or not.
- [ ] Scales up in steps with an on-screen counter showing when the frame budget breaks.
- [ ] Runs in the desktop window on Vulkan and D3D12 and in the browser; each is reported as verified or unverified, with the machine named.
- [ ] A scripted Recording replays deterministically and is a Case; image goldens for fixed frames on all three Backends.
- [ ] Hot-path allocations are zero in steady state, asserted in a Case.
