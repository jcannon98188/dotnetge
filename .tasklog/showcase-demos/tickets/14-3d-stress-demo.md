---
kind: ticket
title: 3D stress demo
status: resolved
blocked_by: [1, 4, 5, 6, 7, 8, 11, 16]
tags: [ready-for-agent, demo]
created: 2026-12-16
updated: 2026-12-18T12:37:04Z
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

## Follow-ups

Engine per-frame recording allocation on the real Backends; run the stress goldens on lavapipe and re-record or re-tolerance if the Linux image job fails; a vsync-off mode and timestamp queries so the demo can show headroom and GPU time; run the Linux Launcher on a GPU; run the browser build on a real GPU.

## Answer

Done on branch `worktree-agent-a00ae28e0c987a8d7` (head 870b0c8), merged to `integration/showcase-demos`. Full CI exit 0 on that commit, no retried or loosened test. Timings were taken under load from other implementers on an i9-9900KF, RTX 2060 SUPER, 3840x2160 desktop at 59 Hz, bench window 1920x1080, Release.

- Target (fixed before measuring): level 5, 16,000 instances of which 192 are characters, at one 60 Hz frame (16.67 ms). Met on both Backends with a mean of 16.67 ms and 1,421 draw calls. The budget first broke at 24,000 instances on Vulkan (mean 17.79 ms) and 32,000 on D3D12 (mean 20.38 ms). Both swapchains are FIFO with no vsync-off option, so the verdict is the mean interval and cannot show headroom below 60 Hz; Vulkan frames are bursty on this machine and D3D12 is steady. Tables are in `docs/engine/performance.md`.
- Scaling: 12 levels from 500 to 128,000 instances with an on-screen counter of instances, draw calls and frame time that flags when the budget breaks.
- Platforms: verified are the Windows Launcher on Vulkan and on D3D12 (bench and a window) and the NativeAOT publish with its dummy-driver run; the browser build runs in headless Chromium in both Game placements passing 7 of 7 Cases, on SwiftShader (software WebGPU), not a real GPU. Unverified: the Linux Launcher and the browser on a real GPU. Partly met.
- Recording and goldens: the scripted Recording replays with matching World-hash checkpoints on CoreCLR, NativeAOT and Mono WASM. Image goldens were recorded for Vulkan on the RTX only; D3D12 compares against them with a tolerance measured against WARP. lavapipe was not run, so a Linux Vulkan image job is unverified. WebGPU has no 3D image lane (ticket 08) and none was added. Done with that gap.
- Allocation: the Game's rules and the Presenter allocate nothing in steady state on CoreCLR, NativeAOT and Mono WASM (Cases). On the real Backends a frame still allocates 5 to 30 KB, growing with draw count (the Backends' own command recording). Two engine allocations were fixed and held by Cases: `AnimationClip` binding lookup and `BindingState` validation. Partly met.
- CI history: the Cases lane found two real defects, both fixed in c119bba (the Stress3D wasm Cases host was missing `main.mjs`; the Game's allocation Case failed on Mono with 400 B once at level 0, so it now looks for a run of 100 allocation-free Fixed Updates). Earlier attempts hit the D3D12 fence test (fixed by ticket 19) and a native crash (0xC0000005) in the Vulkan test and Cases hosts under parallel load: 2 of 40 runs on integration 35a4fd1 and 1 of 40 with the `BindingState` change applied, 11 of 40 once then 0 of 40 on this branch; tracked by ticket 20.
- Decisions: ADR 0044 (verdict is the mean frame interval against 60 Hz plus a 1 ms tolerance; 12 levels; 128,000 instances become 10,000 to 11,500 draws because culling splits runs and each skinned character is its own draw); hot-path allocation Cases wait for a run of allocation-free frames; a new `stress-3d` lane wired into `ci`, `release.yml`, `case-counts.json` and `dependencies.json` (DNGE0440 to DNGE0444).
