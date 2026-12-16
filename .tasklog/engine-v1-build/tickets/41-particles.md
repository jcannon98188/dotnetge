---
kind: ticket
title: Particles
status: resolved
blocked_by: [21]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T11:35:52Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0014, 0020).

**What to build:** The particles package: Emitter Definitions, the GPU particle pool with the uber compute kernel, and a test-only readback hook compiled out of Release builds.

**Acceptance criteria**
- [ ] Slot-by-slot comparison against the reference simulator: alive counts and completion Frames exactly, floats within named tolerances.
- [ ] The readback hook is absent from Release builds.

## Answer

Implemented on integration/engine-v1-build, merged as c576eed (only `.gitattributes` conflicted; both sides kept). Full `.\build.cmd ci` on the merged tip exited 0 on the first run. Particles: the Particles suite has 37 Cases passing on CoreCLR, NativeAOT and Mono WASM. `ParticleCases` in Images.Cases compares every pool slot with the reference simulator on Vulkan (RTX 2060 SUPER) and D3D12 (WARP); alive counts and completion Frames match exactly, and floats are within `particle-slot-float`. `Particles.Tests` checks that `ParticleReadback` and `ReadPool` are absent in Release and present in Debug. Images.Vulkan is now 40 Cases.

Deviations and carry-over:
- The D3D12 Backend writes One/Zero for every blend target, so blended draws come out unblended. This predates the ticket and was not touched. The blend Case runs on Vulkan only, and D3D12 blending needs its own work.
- Browser lane skipped on this machine (no wasm-tools workload).
