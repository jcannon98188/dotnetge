---
kind: ticket
title: Browser canvas presentation
status: claimed
claimed_by: implement-spec-orchestrator
blocked_by: [28, 56]
tags: [ready-for-agent]
created: 2026-12-16
updated: 2026-12-16T19:21:13Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0007, 0008, 0021, 0033).

**What to build:** Presentation of the Graphics Service's backbuffer to a browser canvas through WebGPU: the browser Backend replays the packed Command Stream into a canvas context, the Platform.Browser layer owns canvas sizing, device pixel ratio and resize, and context loss recovers per ADR 0033. Include the browser audio hook that ticket 55 found missing in the `Platform.Browser` worker host (the `dotnetge-audio` path) so a browser Game is heard as well as seen.

**Acceptance criteria**
- [ ] A browser build of a Game draws live to a canvas with the 2D, 3D and GUI Renderers in the Chromium lane, and canvas resize and device pixel ratio changes are handled.
- [ ] The Chromium lane compares a presented canvas frame to a golden within a named tolerance and runs, not skips, on this machine now that `wasm-tools` is installed.
- [ ] Browser audio plays through the Audio Service from the browser worker host, and a Case observes output samples.
- [ ] Context loss and restore is exercised by a Case without a console error.
