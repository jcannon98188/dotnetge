---
kind: ticket
title: .NET 11 WASM execution options
status: resolved
type: research
created: 2026-12-11
updated: 2026-12-11T02:08:32Z
---

## Question

What are the real options for running a .NET 11 game in the browser via WASM, and what does each cost? Cover NativeAOT-LLVM (ILCompiler.LLVM / NativeAOT-WASM status in .NET 11), the Mono-based browser-wasm runtime (interpreter vs AOT), threads (SharedArrayBuffer / wasm threads), SIMD, GC and memory limits, startup time and download size, trimming, and how a managed app calls the browser (JS interop vs raw wasm imports), including how a function-pointer / unmanaged-callable style fits. Primary sources only (dotnet/runtime docs and issues, official .NET docs). Facts and constraints only; no engine recommendation.

## Answer

Researched 2026-12-10 against first-party sources (Learn, dotnet/runtime, dotnet/runtimelab, dotnet/core) and the locally installed SDK 11.0.100. Detail is in branch `research/wasm-execution-options`, file `docs/research/01-wasm-execution-options.md` (commit fdadb1b, pushed, no PR).

Key facts and constraints:
- .NET 11 is GA (11.0.0 on 2026-11-10, STS, supported to 2028-11-14).
- Mono browser-wasm is the only supported, default browser runtime on .NET 11. The SDK sets UseMonoRuntime=true when unspecified (verified in the local SDK).
  - Without AOT it runs an IL interpreter plus a partial "Jiterpreter".
  - AOT (RunAOTCompilation) runs on publish only, needs the wasm-tools (Emscripten) workload, takes minutes or more to build, and produces apps about 2x the size of IL apps. AOT does not trim managed DLLs.
- CoreCLR browser-wasm (interpreter plus R2R reusing RyuJIT) is opt-in via UseMonoRuntime=false and runs the libraries test suite on .NET 11. Its full story targets .NET 12 (epic dotnet/runtime#134337, milestone 12.0.0).
  - P/Invoke into app-supplied native code is not fixed until .NET 12 (#131874).
  - Threads and AOT-style properties are silently ignored (#138765).
  - GC regions are disabled on WASM because linear memory never shrinks (draft PR #138027, which also adds wasm64).
  - Epic #134337 says "Mono WebAssembly packs are being removed in .NET 12".
- NativeAOT for browser-wasm is not usable on .NET 11. The merged dotnet/runtime work (#134781, #134210, #137074) is milestone 12.0-preview1. The compiler can emit a module from stubs only: it "won't link or run yet", GC/EH/unwinding are undetermined, and only single-threaded is targeted. SDK 11.0.100's ILCompilerRuntimeIdentifiers contains no browser-wasm (verified locally).
- NativeAOT-LLVM (runtimelab feature/NativeAOT-LLVM) is an explicitly experimental, WASM-only fork. Its last commit is 2026-09-22 and its packages are 10.0.0-dev built locally with no hosted feed. Multithreading is "far from functional".
  - Raw wasm imports exist only here: [WasmImportLinkage] on a P/Invoke, or static linking with DirectPInvoke.
  - Exception handling is a hybrid of emulated first pass and native second pass over a shadow stack.
- Threads: only Mono has a threaded build (WasmEnableThreads), still experimental (#68162, milestone Future). It needs cross-origin isolation (COOP/COEP headers, SharedArrayBuffer). JSImport/JSExport stay on the main thread, blocking waits are unsupported on the DOM thread, and JS objects have worker affinity. CoreCLR and NativeAOT have no working threads on .NET 11.
- SIMD and exception handling are on by default on Mono (WasmEnableSIMD, WasmEnableExceptionHandling). CoreCLR WASM uses exnref-style EH and PackedSimd lightup.
- Memory: Mono EmccMaximumHeapSize defaults to 2 GB (recommended 256-512 MB desktop, Safari iOS may refuse 2 GB). Linear memory never shrinks. Mono GC heap blocks take about 2x their size in linear memory, so the real ceiling is roughly 800-900 MB of managed heap in one reported app (#136152, open).
- Size, startup and trimming: WebCIL .wasm assemblies, with .br/.gz output. Runtime relink on publish trims the runtime, with a large saving if globalization is disabled. Trim with PublishTrimmed and TrimMode=full. WasmStripILAfterAOT strips IL for most AOT-compiled methods. Partitioned/lazy R2R for CoreCLR WASM is design or planned only.
- Interop on Mono:
  - JSImport/JSExport is source-generated. JSObject, Task and ArraySegment proxies carry GC-handle overhead. Arrays are copied. Span marshals as a MemoryView valid only for the call.
  - Native C/C++ links in through NativeFileReference (Emscripten) and is called with DllImport.
  - Callbacks use [UnmanagedCallersOnly] static methods with a function-pointer argument, but the DllImport signature must use IntPtr (#56145).
  - I found no first-party doc for raw wasm imports on Mono or CoreCLR.
