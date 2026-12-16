---
kind: ticket
title: Sample game presented live on desktop and in the browser
status: resolved
blocked_by: [55, 56, 57, 58]
tags: [ready-for-agent]
created: 2026-12-16
updated: 2026-12-16T22:32:39Z
---

## Question

Parent spec: `engine-architecture/spec` (whole spec); follows ticket 55 (Crate Dash).

**What to build:** Present Crate Dash live: on Windows through the dev Launcher on Vulkan and on D3D12, and in the browser build, with input, the HUD and audio working, and Particles wired into the sample. Fill the gaps ticket 55 left against its acceptance criteria: the sample runs on desktop and in the browser, and the release-candidate pipeline is exercised to the extent it can be without a real tag (a dry run on the hosted pipeline or a documented local equivalent).

**Acceptance criteria**
- [ ] Crate Dash runs in a live window on Vulkan and on D3D12 and plays to completion with keyboard input, HUD and audio.
- [ ] The browser build of Crate Dash runs in the Chromium lane with the HUD and audio, and its Recording still replays with matching World-hash checkpoints.
- [ ] Particles are part of the sample's rendering and covered by its golden frame.
- [ ] The release-candidate pipeline is dry-run, and what it still cannot prove without a real tag and a passing Hardware Lane is written down in the ticket answer.

## Answer

Crate Dash is drawn and heard live (fast-forward merged at feb393d, whose tree is exactly the one that passed build.cmd ci with DOTNETGE_REQUIRE_D3D12=1, exit 0; a first run failed fast on DNGE0006, a README allowed-reference omission, fixed). AC1: the Vulkan and D3D12 Cases draw the Game through the same screen the Launcher uses and match the golden in CI; the desktop lane runs with --driver dummy, so a human watching a real window with real speakers is NOT verified. AC2: the browser Launcher ran 10 of 10 Cases in worker and same-thread placements (SwiftShader, published Mono AOT) covering HUD, audio and a played round; the embedded Recording replays with matching World-hash checkpoints (450/450). Screenshots reviewed show sky, brick walls and floor, crates, the Hero, HUD strip and sparks (no HUD label: the browser has no font handed to the Game). AC3: sparks drawn on Vulkan, D3D12 and the browser, asserted by the golden via SparkFramesDrawn. AC4: dry run done locally, nothing pushed or triggered: build crate-dash --tag v0.1.0-rc.1 (win-x64 Launcher and Server, browser bundle 14.3 MB of 17 MB), build release packed and verified every package at 0.1.0-rc.1 into a local feed, build release-gates fails with DNGE0407 without a passing Hardware Lane as designed. Unproven (written in samples/CrateDash/README.md): gates green on a real tag's commit (needs a passing Hardware Lane on the self-hosted runner), linux-x64 and linux-arm64 builds, GitHub prerelease creation, archives unpacking on another machine, nuget.org trusted publishing, audio actually heard. Browser Cases ran on SwiftShader, not a GPU.
