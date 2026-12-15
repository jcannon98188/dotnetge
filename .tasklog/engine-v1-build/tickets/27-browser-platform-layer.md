---
kind: ticket
title: Browser Platform Layer
status: resolved
blocked_by: [10]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T22:58:15Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0006, 0016).

**What to build:** The own browser Shim and Worker Host with a versioned handshake, input posted at event time, Surface and Storage, and a same-thread fallback, so the headless Game runs on Mono WASM in Chromium.

**Acceptance criteria**
- [ ] The headless Game runs on Mono WASM in headless Chromium and passes the Platform Layer Conformance Suite.
- [ ] The versioned handshake rejects a mismatched Shim.
- [ ] The same-thread fallback runs the same Cases.

## Answer

Merged into integration/engine-v1-build (03c6a58); build.cmd ci exit 0. Browser Platform Layer (src/Platform.Browser, JS modules packed under dotnetge-browser/): Platform Layer Conformance Suite passes 16/16 on Mono WASM in headless Chromium (pinned chrome-headless-shell 159 fetched by `build oracles`) with the Game in a Web Worker, and 16/16 on the page's own thread (same-thread fallback); 12 Shim Cases incl. version-mismatch rejection in both placements; 10 wire Cases plus loopback conformance on CoreCLR/NativeAOT/WASM. Cases lane gained per-suite hosts/wasmArgs. Not done/unverified: only chrome-headless-shell on Windows exercised (no real GPU, headed browser, Firefox, Safari, Linux); no WebGPU adapter/device or Boot Manifest (Rhi.WebGpu ticket); wheel, gamepad, IME, pointer lock, fullscreen, clipboard not wired (Core lacks event kinds/commands); conformance runs use memory-backed Storage, IndexedDB covered only by Shim Cases; only one same-thread Mono runtime per page; browser-only suites not rerunnable via --case; rAF-less worker 16 ms timer fallback unexercised.
