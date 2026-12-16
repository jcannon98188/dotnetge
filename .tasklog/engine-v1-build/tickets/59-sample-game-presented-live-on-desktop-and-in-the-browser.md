---
kind: ticket
title: Sample game presented live on desktop and in the browser
status: open
blocked_by: [55, 56, 57, 58]
tags: [ready-for-agent]
created: 2026-12-16
updated: 2026-12-16
---

## Question

Parent spec: `engine-architecture/spec` (whole spec); follows ticket 55 (Crate Dash).

**What to build:** Present Crate Dash live: on Windows through the dev Launcher on Vulkan and on D3D12, and in the browser build, with input, the HUD and audio working, and Particles wired into the sample. Fill the gaps ticket 55 left against its acceptance criteria: the sample runs on desktop and in the browser, and the release-candidate pipeline is exercised to the extent it can be without a real tag (a dry run on the hosted pipeline or a documented local equivalent).

**Acceptance criteria**
- [ ] Crate Dash runs in a live window on Vulkan and on D3D12 and plays to completion with keyboard input, HUD and audio.
- [ ] The browser build of Crate Dash runs in the Chromium lane with the HUD and audio, and its Recording still replays with matching World-hash checkpoints.
- [ ] Particles are part of the sample's rendering and covered by its golden frame.
- [ ] The release-candidate pipeline is dry-run, and what it still cannot prove without a real tag and a passing Hardware Lane is written down in the ticket answer.
