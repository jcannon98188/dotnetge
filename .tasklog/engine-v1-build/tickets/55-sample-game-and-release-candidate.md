---
kind: ticket
title: Sample game and release candidate
status: resolved
blocked_by: [29, 36, 39, 45, 48, 51, 53, 54]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T18:11:13Z
---

## Question

Parent spec: `engine-architecture/spec` (whole spec).

**What to build:** A small 2D sample Game using the packages end to end (rendering, GUI, physics, audio, networking, HMR in dev) with a recorded Recording, a desktop build and a browser build, and a release-candidate build through the release pipeline.

**Acceptance criteria**
- [ ] The sample builds and runs on desktop and in the browser.
- [ ] Its Recording replays in the Merge Gate with matching World-hash checkpoints.
- [ ] A release candidate is produced by the release pipeline after the Hardware Lane passes on its exact commit.

## Answer

Crate Dash sample Game merged (d7f2a5a); build.cmd ci exit 0 with the browser lanes actually running (wasm-tools installed): CrateDash passes on coreclr, aot and wasm. It is drawn through Renderer2D sprites and the Gui.Renderer HUD with a lavapipe golden frame (passes on the RTX 2060 SUPER; 1227 of 123200 texels differ by at most one level) and its Recording replays with cues mixed through the Offline Backend, 450 World-hash checkpoints matching. AC1 (builds and runs on desktop and in the browser) is met only as tests/offline renders: nothing presents a frame to a window or canvas yet, and the browser has no audio hook; tickets 56-59 are added to close that. AC2 (Recording replays with matching checkpoints) met locally. AC3 (release candidate after the Hardware Lane passes on its exact commit) is NOT demonstrated: the pipeline is wired but has never run, needing a real tag and a passing Hardware Lane. Also not done: Particles not wired into the sample; Linux NativeAOT and linux-arm64 builds unverified.
