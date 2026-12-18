---
kind: ticket
title: 2D stress demo
status: claimed
claimed_by: implementer-13
blocked_by: [1, 2, 10, 11, 16, 17, 18]
tags: [ready-for-agent, demo]
created: 2026-12-16
updated: 2026-12-18T07:45:25Z
---

## Question

Parent spec: `showcase-demos/spec`; a sample project beside CrateDash under `samples/`.

**What to build:** A sample game that pushes the 2D renderer to the extreme: tens of thousands of animated sprites, large particle systems, and a physics-driven section, running live in a window on Vulkan and D3D12 and in the browser, with an on-screen counter for entity count, particle count and frame time. Ships through the same release pipeline and Launcher as CrateDash.

**Acceptance criteria**
- [ ] A target is set from the baseline and recorded here (sprites and particles at a stated frame time on stated hardware), and the demo reports the measured result against it, met or not.
- [ ] The demo scales entity counts up in steps and the on-screen counter shows when the frame budget breaks.
- [ ] Runs in the desktop window on Vulkan and D3D12 and in the browser; each is reported as verified or unverified, with the machine named.
- [ ] A scripted Recording replays deterministically and is a Case; image goldens for fixed frames.
- [ ] Hot-path allocations are zero in steady state, asserted in a Case.
