---
kind: ticket
title: "Managed WebGPU: bindings and browser interop"
status: resolved
type: research
created: 2026-12-11
updated: 2026-12-11T02:06:39Z
---

## Question

What is the current state of using WebGPU from managed C#? Cover the webgpu.h / Dawn / wgpu-native C API as a binding source, existing .NET bindings (e.g. Silk.NET WebGPU, wgpu-based), how WebGPU is reached from .NET WASM in the browser (JS interop vs generated imports), and whether one binding surface can serve both native WebGPU and browser WebGPU. Include spec maturity and browser support as of today. Primary sources only (W3C WebGPU spec, webgpu-native/webgpu-headers, project repos). Facts only.

## Answer

Research as of 2026-12-10. Detail, sources and an unverified list: branch `research/managed-webgpu`, file `docs/research/02-managed-webgpu.md`.

Spec and browsers
- W3C WebGPU is a Candidate Recommendation Draft (16 Nov 2026, previous 15 Sep 2026). It is a JS/IDL API with no C ABI of its own.
- Browser support (MDN BCD + gpuweb wiki): Chrome/Edge 113 on Windows/macOS/ChromeOS. Linux only from Chrome 144 on Intel Gen12+ (other hardware needs flags). Chrome Android 121 (GPU-gated). Firefox 141 on Windows and macOS Apple silicon only (partial), no Linux, no Android. Safari 26 on macOS/iOS. MDN marks it "limited availability", not Baseline, and secure-context only. caniuse disagrees on Firefox; BCD and the wiki were preferred.

C API as binding source
- webgpu.h (webgpu-native/webgpu-headers) is the "stable" C header. It has no tags or releases, only a moving main.
- webgpu.yml/webgpu.json is the machine-readable source of truth, and the README invites binding authors to use it.
- It uses an async model of futures plus callback modes (WaitAny / ProcessEvents / AllowSpontaneous). Spontaneous callbacks can fire on any thread.
- The core header has no canvas surface type. Only native surface sources (HWND, Xlib, Wayland, XCB, Metal, Android) are in it.
- Implementations:
  - Dawn: daily tagged releases, latest v20261209.
  - wgpu-native: latest v29.0.1.1 (2026-06-23), which lags upstream wgpu v31. It ships prebuilt Win/macOS/Linux binaries. It has wgpu-specific extensions in wgpu.h that churn between releases. Its README says it does not yet fully implement the stable header.
  - emdawnwebgpu: implements webgpu.h on top of browser WebGPU (see below).

Existing .NET bindings
- Silk.NET.WebGPU 2.23.0 (2026-01-23, MIT) is in ad-hoc maintenance. Silk.NET 3.0 is still unreleased.
- Alimer.Bindings.WebGPU 1.8.0 (2026-11-20, net10/net11, MIT) wraps wgpu-native; its README says v27.0.4.0.
- Evergine.Bindings.WebGPU 2026.3 (net10).
- WGPU.NET is stale (2023).
- None was verified to run under browser WASM.

Browser interop
- emdawnwebgpu is Dawn's webgpu.h implementation for Emscripten. It is consumed as an Emscripten port (--use-port, Emscripten 4.0.10+ for the newest port). Only the core webgpu.h parts are stable. Its JS half cannot be precompiled and must be supplied at the final link.
- .NET WASM supports linking native libs through NativeFileReference with the wasm-tools (Emscripten) workload. Callbacks must be [UnmanagedCallersOnly].
- SkiaSharp.NativeAssets.WebAssembly 4.157 already links emdawnwebgpu into a .NET 11 Mono browser app.
- dotnet/runtime#138764 (open, 2026-12-05) reports that the CoreCLR browser link targets drop packages' js-library and use-port additions. It also states CoreCLR is the only browser runtime for net12.0.
- In .NET 11, browser WASM is still Mono. CoreCLR-WASM and NativeAOT-for-WASM are advancing, and native re-link now works on CoreCLR WASM.
- The alternative is [JSImport]/[JSExport] straight to navigator.gpu. That needs AllowUnsafeBlocks. JSObject/Task/ArraySegment proxies are costly, and Span cannot be a parameter of an imported JS method. A third-party NetWasm.IMGUI project uses a zero-copy packed-buffer-per-frame pattern, but on a different runtime.

One binding surface for native and browser
- At the C ABI level, yes: webgpu.h covers Dawn, wgpu-native and emdawnwebgpu, so one webgpu.yml-generated surface fits all three.
- Differences: the implementation is a runtime-loaded library on native but must be statically linked via Emscripten in the browser. Surface creation differs. The Emscripten toolchain version is coupled to the .NET runtime pack. Native-only extensions (wgpu/Dawn) are not in the browser feature set. The JS interop path is a different surface (the JS API, not webgpu.h).
