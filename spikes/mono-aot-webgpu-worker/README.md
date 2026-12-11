# SPIKE: Mono AOT + WebGPU render loop in a Web Worker (engine-architecture/19)

**Throwaway. Never merged. Not engine code.** It exists to answer five questions behind ADR 0006 / ADR 0008.
Findings are recorded on the ticket; this file is the evidence index.

## What it is

- `Program.cs`: a stand-in "Game": a per-Frame `[JSExport] Frame(double, int, double)`, 10,000 animated instances, input read
  from a batched buffer in linear memory, a packed command stream written to linear memory and handed to JS with one
  `[JSImport] Submit(int ptr, int len)`. **All per-Frame interop is blittable** (no strings, no arrays, no `MemoryView`).
- `wwwroot/game-host.js`: the "game half": boots .NET, owns WebGPU, runs the Frame loop on `requestAnimationFrame`, decodes the
  command stream (Clear, SetUniforms, WriteInstances, Draw, End) against WebGPU. Talks to the platform half **only** through
  `port` messages, so the same module runs in a Worker or in-process.
- `wwwroot/main.js`: the "platform half": owns the canvas and DOM input; placements `?mode=worker|channel|direct`,
  flush policy `?flush=raf|event`, pointer source `?raw=1` (`pointerrawupdate`), `?stall=<ms>` (busy-spin once per 60 frames).
- `serve.mjs`: static server that deliberately sends **no COOP/COEP** headers.
- `run-spike.mjs` / `summarize.mjs`: Playwright (Edge channel, headless, real GPU) driver and table printer.
- `results/*.json|png`: raw measurements and screenshots of the presented canvas.

Build: `dotnet publish -c Release [-p:Aot=true] --artifacts-path out/<name>` with .NET SDK 11.0.100 + `wasm-tools`.
Run: `npm install`, then `node run-spike.mjs out/aot/publish/Spike/release/wwwroot aot --configs=worker:raf,...`.

## Environment

Windows 11, Edge/Chromium 158 headless via Playwright, NVIDIA (Turing) adapter via real WebGPU, display cadence about 57 Hz
(rAF interval 17.4 to 17.6 ms), .NET 11.0.1 runtime, single-threaded Mono `browser-wasm`, no `WasmEnableThreads`,
`crossOriginIsolated === false`, `SharedArrayBuffer` undefined. Inputs are synthesised by Playwright (CDP) with random phase.

## Findings

1. **Mono AOT in a dedicated worker works.** Boots (about 450 to 700 ms on localhost, uncached), runs a `requestAnimationFrame` loop in
   the worker (`DedicatedWorkerGlobalScope.requestAnimationFrame` exists in Chromium), WebCIL assemblies (`*.wasm`) load,
   `Console.WriteLine` reaches the page console, `Task.Delay(50)` took 54 to 57 ms, a 10 ms `System.Threading.Timer` ticked 10 times in 105 ms.
   AOT publish took 56 s here. AOT `dotnet.native.wasm` is 5.8 MB against 1.6 MB for the interpreter build; managed `.wasm`
   assemblies are the same size (Mono AOT keeps the IL).
2. **WebGPU from the worker works.** `navigator.gpu` is present in the worker, `OffscreenCanvas` from `transferControlToOffscreen()`
   is configured and presented to; screenshots (`results/*.png`) show 10,000 triangles composited on the page. The OffscreenCanvas
   also round-trips into C# as a `JSObject` and back into a `[JSImport]`. The per-Frame packed command stream
   (`WriteInstances` = 320 KB at 10k instances) goes through one `Submit(ptr,len)` and is replayed by a small JS executor.
3. **Pointer lock works with a transferred canvas.** `requestPointerLock()` on the placeholder canvas succeeds
   (`pointerLockElement === canvas`), the DOM `movementX/Y` deltas reach the game (40 of 40 delivered, identical to the same-thread
   placement). Not verified: leaving the lock (a synthetic Escape does not release it under automation).
4. **Input latency.** `postMessage` hop of a transferable Float64Array batch: **0.6 to 0.9 ms p50, p95 at most 1.0 ms** (AOT; clock resolution 0.1 ms).
   End-to-end, main-thread handler to the game's Frame (p50 / p95, ms; `direct` = no message hop):

   | pointer source | flush policy | direct | channel (same thread) | worker |
   |---|---|---|---|---|
   | `pointermove` (frame-aligned) | per rAF | 0.1 / 0.2 | 17.4 / 18.1 | 17.4 / 18.0 |
   | `pointermove` (frame-aligned) | at event time | n/a | n/a | 17.4 / 18.1 |
   | `pointerrawupdate` | per rAF | 7.8 / 16.3 | 25.6 / 33.6 | 26.1 / 34.2 |
   | `pointerrawupdate` | at event time | 7.8 / 16.3 | n/a | **7.6 / 16.0** |

   Reading: per-rAF batching adds one display frame; posting at event time from a raw (unaligned) pointer source removes
   it and matches the same-thread baseline. With frame-aligned `pointermove` the worker costs one frame whatever the flush policy,
   because the aligned event and the worker's rAF fire together and the 0.1 to 1 ms hop misses it.
   Caveats: `pointerrawupdate` is Chromium-only; Firefox and Safari were not measured.
5. **Same-thread placement works** with the identical message protocol (`channel`) and with no message hop (`direct`); same
   frames, same pixels.
6. **Why the worker is worth it:** with a 150 ms stall once per 60 frames (stand-in for a GC pause or long Frame), the
   main thread's rAF cadence stays at max 18.8 ms with 0 hitches over 50 ms when the game is in the worker, against max 141 ms
   and 9 hitches over 50 ms when the game shares the main thread.
7. **AOT vs interpreter** on this workload is modest: Frame cost 0.7 ms vs 1.0 ms (10k instances), compute probe 1.2 ms vs 2.5 ms
   per 50k trig iterations (libm-bound, so understates AOT). Do not read this as an AOT benchmark.

## Not verified

- **Firefox and Safari.** The only automated Firefox available (Playwright build, 137) has no WebGPU in release, so nothing could
  run (`probe-firefox.mjs`). Safari 26 not available. ADR 0008 lists both as V1 browsers; this needs a real-machine check.
- Headed runs, real mouse hardware, non-60 Hz displays, keyboard-event latency, other GPUs/OSes, Linux Chromium.
- CoreCLR-WASM (the .NET 12 successor) in a worker; ADR 0006 already tracks it.
