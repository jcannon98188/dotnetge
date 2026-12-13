---
kind: ticket
title: Check the worker-hosted browser spike in Firefox and Safari
status: closed
type: task
created: 2026-12-11
updated: 2026-12-11T20:05:25Z
---

## Question

ADR 0006 and ADR 0008 now rest on a spike that ran only in Chromium 158 (Windows). ADR 0008 lists Firefox on Windows and Apple-silicon macOS, and Safari 26, as V1 browsers, and nobody has run the worker-hosted design in them. HITL: needs real Firefox (a release with WebGPU, 141 or later) and Safari 26 on machines you control.\n\nCheck out branch `research/spike-mono-aot-webgpu-worker`, build `spikes/mono-aot-webgpu-worker` (AOT, `-p:Aot=true`), serve `wwwroot` with `serve.mjs` (no COOP/COEP headers), and open `?mode=worker`, `?mode=channel` and `?mode=direct` in each browser. Record, per browser:\n\n1. Does it boot and render (the page shows 10,000 triangles and `window.__spike.ready` is true)? If not, the exact error (`window.__spike.error`).\n2. Is `navigator.gpu` present in a dedicated worker, and does `OffscreenCanvas` present from the worker?\n3. Does pointer lock work on the placeholder canvas in `?mode=worker`?\n4. Which pointer events exist (`pointerrawupdate` is Chromium-only), and what is handler-to-Frame latency for `pointermove` in worker vs `direct`? (`window.__spike.requestDump()`, then read `window.__spike.dump.mainHandlerToCsFrameMs`.)\n5. Does `?stall=150` leave the main thread responsive in worker mode (`window.__spike.mainIntervals`)?\n\nIf worker-hosted fails in a V1 browser, the follow-up decision is whether that browser falls back to the same-thread placement or is dropped from V1; do not make that decision here, record the facts. Update ADR 0006's "Not yet verified" bullet with the result.

## Answer

Removed from the frontier by the user for now. Not ruled out of scope: Firefox and Safari 26 remain unverified for the worker-hosted browser design (ADR 0006) and are tracked as fog on the map.
