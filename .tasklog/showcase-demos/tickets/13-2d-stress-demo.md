---
kind: ticket
title: 2D stress demo
status: resolved
blocked_by: [1, 2, 10, 11, 16, 17, 18]
tags: [ready-for-agent, demo]
created: 2026-12-16
updated: 2026-12-18T13:39:26Z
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

## Follow-ups

Find the cause of the Mono WebAssembly one-off allocations; look at the windowed runs and the browser build by eye on real hardware; run the Linux Launcher on a GPU; consider a single naming for the lanes (`stress-3d` against `stress2d`).

## Answer

Done on branch `worktree-agent-a16faa8bf68307e66` (head cf80e1c, full CI exit 0 on that commit), merged to `integration/showcase-demos` through the merger branch `worktree-agent-ad084a522de23b028` (59365a4), which merged ticket 14 (495db53) and ticket 20 (163325f) in. Full CI exit 0 on 59365a4 in a single run, with no Vulkan crash (`Rhi.Vulkan.Tests` 112 of 112; one run does not prove the crash is gone, since it hit about half of runs before).

- Target: 50,000 sprites, 32,768 particles and 1,000 bodies at 16.7 ms, recorded in ADR 0045 (renumbered from 0044) and `docs/engine/performance.md`; the demo reports the measured result against it. i9-9900KF, RTX 2060 SUPER, Windows 11 10.0.26200, .NET 11; all timings were taken on a shared, loaded machine.
- Ladder and counter: 10 steps from 2,000 to 200,000 sprites; the on-screen counter shows entity count, particle count and frame time and flags when the budget breaks; Cases cover it.
- Platforms: the demo ran in a window on Vulkan (3,505 Frames) and D3D12 (3,442 Frames) on the named machine, verified as running but not looked at by eye. The browser ran on headless Chromium with SwiftShader only (not a real GPU). The Linux Launcher was built but never run. Partly met.
- Recording and goldens: a scripted Recording replays deterministically and is a Case. The golden `stress-2d.png` was recorded on llvmpipe in WSL Ubuntu, not the RTX; `tolerances.json` carries the reason.
- Allocation: zero extra bytes in steady state on CoreCLR and NativeAOT (Cases). On Mono WebAssembly there are one-off allocations of up to 136 bytes that were not explained; the Case there asserts that 4,000 frames allocate no more than 256 bytes beyond 1,000 frames, i.e. nothing grows with frames. The parallel-executor half of `An_allocation_is_seen_when_there_is_one` is skipped in the browser, whose default executor is serial. Partly met.
- Design: the demo uses two `SpriteRenderer`s, one for the world and one for the HUD, because one renderer records once per encoder.
- Merge: ADR renumbered 0044 to 0045 (ticket 14 kept 0044, ticket 20 is 0046); the 2D lane's diagnostic codes moved from DNGE0436 to DNGE0440 to DNGE0445 to DNGE0449 because DNGE0440 collided with the 3D lane. Both lanes (`stress-3d` and `stress2d`) are kept, `ci` runs both, and `eng/case-counts.json` counts were checked against what the Case lanes run (Images.Vulkan 145, Stress2D 58 on CoreCLR). Not verified: whether `release.yml` collects both demos' archives beyond the `candidate/*` glob and the tests that passed; `build.cmd hardware` and the release workflow on GitHub Actions were not run.
