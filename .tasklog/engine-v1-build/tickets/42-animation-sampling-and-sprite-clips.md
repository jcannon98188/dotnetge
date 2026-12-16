---
kind: ticket
title: Animation sampling and Sprite Clips
status: resolved
blocked_by: [12, 21]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T10:02:03Z
---

## Question

Parent spec: `engine-architecture/spec` (ADR 0015).

**What to build:** The shared animation sampling library, Sprite Clips and baked Animation Events.

**Acceptance criteria**
- [ ] Sampling matches a reference for random curves and times.
- [ ] A Sprite Clip plays in a headless Game with Animation Events firing on the expected Frames.

## Answer

Implemented on integration/engine-v1-build, merged as bd93e3a. Animation sampling and Sprite Clips: Animation.Cases 54/54 on CoreCLR, AOT and Mono WASM. Full `.\build.cmd ci` on the merged tip exited 0. An earlier run's Rhi.Vulkan.Tests native crash did not recur, and that project passes in isolation (89/89). The change fragment is `changes/0042-animation-sampling-and-sprite-clips.md`, kind `spi`. Browser lane skipped on this machine (no wasm-tools workload).
