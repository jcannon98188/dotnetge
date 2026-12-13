---
kind: ticket
title: Browser V1 runtime strategy
status: resolved
type: grilling
created: 2026-12-11
updated: 2026-12-11T03:26:08Z
---

## Question

NativeAOT is not available for browser WASM in .NET 11: Mono (interpreter or AOT) is the only shipping runtime, CoreCLR-WASM is opt-in and lands properly in .NET 12, threads are Mono-only/experimental, and memory is capped at 2 GB (see the WASM execution options, source generator/NativeAOT and managed WebGPU research tickets). Decide what the browser V1 runtime story is: Mono AOT vs interpreter, whether and how we target CoreCLR-WASM, single-threaded-only for V1, how the standing "NativeAOT and trim-safe" constraint is reworded for the browser, and how we keep the engine runtime-agnostic across Mono, CoreCLR and NativeAOT. Check against the design-for platforms.

## Evidence

Facts from the WASM execution options research (branch research/wasm-execution-options, docs/research/01-wasm-execution-options.md) and a fresh worker-feasibility check this session: Microsoft documents single-threaded .NET in a Web Worker; OffscreenCanvas, requestAnimationFrame and WebGPU in workers are supported in current Chrome, Edge, Safari 26 and partly Firefox; Gamepad, Audio, Pointer Lock, Fullscreen and Clipboard are Window-only; SharedArrayBuffer needs cross-origin isolation.

## Answer

Decided in a grilling session; recorded in ADR 0006.

1. **Runtime.** Browser V1 ships on .NET 11 Mono, AOT-compiled at publish (`RunAOTCompilation`) and interpreted in dev builds. CoreCLR-WASM and NativeAOT-WASM are not V1 targets.
2. **Threads and hosting.** .NET stays single-threaded (no `WasmEnableThreads`, no COOP/COEP). The browser Platform Layer splits into a main-thread shim (canvas and all DOM-only input and devices) and a worker host (Game, Frame loop, WebGPU on an `OffscreenCanvas`), joined by one message protocol. Input crosses as one batched transferable buffer per animation frame; a `SharedArrayBuffer` ring is a later opt-in. The same protocol runs in-process on the main thread as a fallback placement. Portable code never blocks on a `Task`, lock or wait.
3. **Seam.** Runtime-specific browser code (`[JSImport]`/`[JSExport]`, Emscripten linking, Mono- or CoreCLR-only switches) lives only in the browser Platform Layer packages. Core and Game Module code compile unchanged on any runtime, with no runtime `#if`. Per-Frame interop is blittable only.
4. **Standing constraint reworded.** Engine and game code must be NativeAOT- and trim-compatible (AOT/trim analyzers on), verified by a NativeAOT publish on Windows and Linux in CI. The browser runs Mono AOT, which keeps full assemblies for reflection metadata and must not be relied on.
5. **Memory.** Documented browser budget of about 512 MB of linear memory. Bulk asset payloads are streamed to the GPU and released rather than kept resident.
6. **Successor path.** Mono WASM packs are removed in .NET 12. The browser moves to CoreCLR-WASM when the baseline moves to .NET 12, as a swap behind the Platform Layer; that bump is a later packaging and versioning decision. A non-blocking CoreCLR-WASM smoke lane runs in CI meanwhile.

**Design-for platforms.** macOS, iOS, Android and consoles are unaffected: the NativeAOT-compatibility rule keeps the engine usable under NativeAOT and no-JIT targets, and nothing here is desktop-only or JIT-only.

**Open risks.** Mono AOT with WebGPU in a worker is unverified (spike ticket "Spike: Mono AOT and WebGPU render loop in a Web Worker"). CoreCLR worker hosting (dotnet/runtime #137504) currently needs `SharedArrayBuffer` and COOP/COEP. SDL3's Emscripten backend renders on the main thread only, so SDL3 is a poor fit for the browser half; the Platform Layer ticket decides.
