---
kind: ticket
title: "Spike: Mono AOT and WebGPU render loop in a Web Worker"
status: resolved
type: prototype
created: 2026-12-11
updated: 2026-12-11T06:42:41Z
---

## Question

The browser V1 design (see Browser V1 runtime strategy and ADR 0006) hosts the Game and its WebGPU rendering in a dedicated Web Worker on single-threaded Mono AOT, with the main thread forwarding DOM input. No one has been verified doing this. Build the cheapest throwaway prototype that answers:

1. Does a Mono AOT `browser-wasm` build (no `WasmEnableThreads`, no COOP/COEP) boot and run a `requestAnimationFrame` loop inside a dedicated worker, including WebCIL loading, timers and console?
2. Does `[JSImport]` of `OffscreenCanvas` and `navigator.gpu` work in the worker, and can it present a WebGPU frame to a canvas transferred from the main thread?
3. Does pointer lock still work on a canvas whose control was transferred to an `OffscreenCanvas`? If not, what is the workaround?
4. What is the measured input latency of batched transferable `postMessage` (one batch per animation frame) against a same-thread baseline?
5. Does the same-thread placement of the same message protocol work as a fallback?

Record the prototype as a linked asset on a throwaway branch; do not merge it. Outcome decides whether worker-hosted stays the V1 default or falls back to same-thread. Also feeds the rendering abstraction ticket's browser path and the platform-layer ticket's browser half.

## Answer

**Worker-hosted stays the V1 browser default.** All five questions answered in Chromium 158 (Windows, headless via Playwright, real NVIDIA WebGPU adapter, single-threaded Mono, no `WasmEnableThreads`, `crossOriginIsolated === false`). Firefox and Safari could not be verified (see below).

1. **Mono AOT boots and runs in a dedicated worker.** Yes. WebCIL (`.wasm`) assemblies load, `requestAnimationFrame` exists in the worker and drove the loop at the display cadence (about 17.5 ms), `Console.WriteLine` reaches the page console, `Task.Delay(50)` took 54 to 57 ms and a 10 ms `System.Threading.Timer` ticked 10 times in 105 ms. Boot is about 450 to 700 ms on localhost, uncached. AOT publish took 56 s; AOT `dotnet.native.wasm` is 5.8 MB against 1.6 MB for the interpreter build, with identical managed `.wasm` assemblies.
2. **`[JSImport]`/WebGPU from the worker presents to a transferred canvas.** Yes. `navigator.gpu` works in the worker, an `OffscreenCanvas` from `transferControlToOffscreen()` is presented to (screenshots show 10,000 triangles on the page), and the `OffscreenCanvas` round-trips into C# as a `JSObject` and back into a `[JSImport]`. The per-Frame packed command stream went through one `Submit(ptr, len)` and a small JS executor; all per-Frame interop was blittable (input copied into linear memory, commands read from linear memory).
3. **Pointer lock still works** on the placeholder canvas after control transfer: `pointerLockElement === canvas`, 40 of 40 `movementX/Y` deltas reached the game, identical to the same-thread placement. No workaround needed. Not verified: leaving the lock (a synthetic Escape does not release it under automation).
4. **Input latency.** The batched transferable `postMessage` hop is 0.6 to 0.9 ms p50 and at most 1.0 ms p95. End-to-end, though, the result changes the design: per-animation-frame batching (as ADR 0006 originally said) adds a whole display frame, and frame-aligned `pointermove` costs one frame in the worker regardless of flush policy (aligned event and worker rAF fire together). Handler-to-Frame p50 / p95 in ms:
   - `pointermove`, any flush policy: direct 0.1 / 0.2, same-thread over MessageChannel 17.4 / 18.1, worker 17.4 / 18.0.
   - `pointerrawupdate`, per-rAF flush: direct 7.8 / 16.3, worker 26.1 / 34.2.
   - `pointerrawupdate`, event-time flush: direct 7.8 / 16.3, **worker 7.6 / 16.0** (equal to baseline).
   Decision: the browser Platform Layer posts small transferable batches at event time and uses `pointerrawupdate` where it exists (Chromium); elsewhere pointer input costs one frame in the worker placement. ADR 0006 amended.
5. **Same-thread placement works** with the same protocol over an in-process `MessageChannel`, and with a direct call (no message hop): same frames, same pixels.

**Why the worker is worth keeping:** a 150 ms stall once per 60 frames (stand-in for a GC pause or long Frame) left the main thread's cadence at max 18.8 ms with no hitch over 50 ms in the worker, against max 141 ms and nine hitches over 50 ms when the Game shared the main thread.

**AOT vs interpreter** is modest on this libm-bound workload (Frame 0.7 vs 1.0 ms at 10k instances); do not read it as an AOT benchmark.

**Not verified:** Firefox and Safari 26 (the only automated Firefox, Playwright's 137, has no WebGPU in release, so nothing ran), headed and real-hardware input, keyboard-event latency, Linux, other GPUs. Measurements come from one machine with synthetic CDP input at random phase and 0.1 ms timer resolution.

Prototype and raw results: branch `research/spike-mono-aot-webgpu-worker` (never merged), `spikes/mono-aot-webgpu-worker/README.md` and `results/`. ADR 0006 and ADR 0008 updated; no GLOSSARY change needed (an Input Batch is still what the Game sees per Frame, however early the Platform Layer sends it).
