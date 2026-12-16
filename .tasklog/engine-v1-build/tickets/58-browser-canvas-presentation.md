---
kind: ticket
title: Browser canvas presentation
status: resolved
blocked_by: [28, 56]
tags: [ready-for-agent]
created: 2026-12-16
updated: 2026-12-16T21:19:34Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0007, 0008, 0021, 0033).

**What to build:** Presentation of the Graphics Service's backbuffer to a browser canvas through WebGPU: the browser Backend replays the packed Command Stream into a canvas context, the Platform.Browser layer owns canvas sizing, device pixel ratio and resize, and context loss recovers per ADR 0033. Include the browser audio hook that ticket 55 found missing in the `Platform.Browser` worker host (the `dotnetge-audio` path) so a browser Game is heard as well as seen.

**Acceptance criteria**
- [ ] A browser build of a Game draws live to a canvas with the 2D, 3D and GUI Renderers in the Chromium lane, and canvas resize and device pixel ratio changes are handled.
- [ ] The Chromium lane compares a presented canvas frame to a golden within a named tolerance and runs, not skips, on this machine now that `wasm-tools` is installed.
- [ ] Browser audio plays through the Audio Service from the browser worker host, and a Case observes output samples.
- [ ] Context loss and restore is exercised by a Case without a console error.

## Answer

Browser canvas presentation merged (1d32799); build.cmd ci exit 0 on the merged tip, run once, no flakes. New Launcher tests/DotNetGE.Launcher.Browser.Canvas draws the 3D, 2D and GUI Renderers live to the page canvas in worker and same-thread placements; canvas resize and device-pixel-ratio changes are followed (backbuffer and display scale). The Chromium lane compares a canvas screenshot to golden/canvas.png with named tolerances (canvas-channel 4, canvas-pixel-fraction 0.005), a second Case proves an altered or black frame fails, and 9 of 9 Cases passed in each placement (18 total); a skipped Case now fails the lane. Browser audio: the Worker Host loads the audio hook and the Audio Service loops a 440 Hz tone; the Case checks the Audio Lock holds output silent, clicks with a trusted DevTools event, then observes output meter levels (peak above 0.05, rms above 0.02), which is levels via the engine probe(), not individual samples. Context loss: hiding and re-showing the canvas keeps the Game running, re-presents to match the golden, no console error. Mono AOT bundle 13,490,983 bytes against a 17,000,000 budget. Not verified: the golden is recorded on SwiftShader and only checked on that adapter; context loss was exercised by hiding the canvas, not by forcing a real GPU device loss; no hardware-GPU browser run. Not done: the CrateDash browser Launcher still draws and plays nothing (ticket 59). WebGpuBackend needs the float32-filterable feature for 3D shadow maps; the Launcher declares it.
