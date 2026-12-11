# Research 02: Managed WebGPU, bindings and browser interop

Ticket: `engine-architecture/02`. Research date: 2026-12-10. Facts and constraints only; no engine design decisions.

Every claim carries its source and the version or date it was read at. "Not verified" marks things I could not confirm from a primary source. Release dates and version numbers marked (API) come from the GitHub releases/tags API or NuGet registration API queried on 2026-12-10.

## 1. Spec maturity and browser support

### Spec

- The W3C WebGPU spec (https://www.w3.org/TR/webgpu/) is a **W3C Candidate Recommendation Draft dated 16 November 2026**. Previous version: 15 September 2026 (`CRD-webgpu-20260915`). It is not yet a Recommendation. Editors: Google, Mozilla, Apple. Read 2026-12-10.
- The editor's draft (https://gpuweb.github.io/gpuweb/) is a separate, newer-moving document (status `ED`).
- WebGPU is a JavaScript/IDL API. The spec defines no C ABI. The C ABI is a separate effort (section 2).
- Shading language is WGSL (separate W3C spec). The webgpu-headers repo tracks WGSL language-feature additions (for example the 2026-09-29 commit "Add atomic_vec2u_min_max" in https://github.com/webgpu-native/webgpu-headers).

### Browser support (as of 2026-12-10)

Primary sources: MDN browser-compat-data `api/GPU.json` (https://github.com/mdn/browser-compat-data/blob/main/api/GPU.json, main branch, read 2026-12-10) and the gpuweb Implementation Status wiki (https://github.com/gpuweb/gpuweb/wiki/Implementation-Status, read 2026-12-10, version numbers only, no dates).

| Browser | Status |
|---|---|
| Chrome / Edge (Dawn) | Chrome 113 on ChromeOS, macOS, Windows. Chrome 144 added Linux, Intel Gen12+ GPUs only (BCD). Wiki also lists NVIDIA on Wayland in 147; other Linux hardware needs flags. Windows ARM64 not shipped (flag only). Edge mirrors Chrome. |
| Chrome Android | 121 (BCD; wiki: Android 12+ on ARM/Qualcomm/Intel; Imagination GPUs from Android 16 / Chrome 139; Samsung Xclipse TBD). |
| Firefox (wgpu) | BCD marks it partial. Windows since 141. macOS Tahoe on Apple silicon since 145, older macOS on Apple silicon since 147. No macOS on Intel. **No Linux** (BCD) / "Nightly only, expected 2026" (wiki). Not in service workers. Android: not supported. |
| Safari | 26 on macOS, iOS, iPadOS, visionOS (BCD, wiki). |
| Servo | Not shipped (wiki). |

- MDN page (https://developer.mozilla.org/en-US/docs/Web/API/WebGPU_API, last modified 2 Sep 2026): "Limited availability", not Baseline. Secure context (HTTPS) only.
- Discrepancy: the caniuse WebGPU page (https://caniuse.com/webgpu, read via a fetch tool summary, so treat as lower confidence) lists no Firefox version as supported and Safari as partial from 26.0, which disagrees with BCD and the wiki. BCD and the wiki are the more primary sources and are used above.
- Consequence for V1 targets: browser WebGPU on Linux is Chrome/Edge on Intel Gen12+ (or flagged hardware) only; Firefox on Linux is unsupported. Windows has Chrome, Edge, Firefox. Android Chrome works on supported GPUs.

## 2. webgpu.h (C API) as binding source

Source: https://github.com/webgpu-native/webgpu-headers (README and `webgpu.h`, main branch, last push 2026-09-29, license BSD-3-Clause).

- `webgpu.h` is "the stable C header", "a C API equivalent of the WebGPU API for JavaScript", for native and Wasm. The README says it is designed so other-language bindings can be built on it.
- `webgpu.yml` (and the same data as `webgpu.json`) is the **machine-readable source of truth**; `webgpu.h` is generated from it (`make gen`, Go generator in `gen/`). `schema.json` defines the YAML schema. The README explicitly invites binding authors to use it and to contribute missing semantic info.
- The repo has **no tags or GitHub releases** (API query returned none); it is a moving `main`. No version macro was found in `webgpu.h`. Not verified whether downstream implementations pin a specific commit through a documented policy.
- The header has an async model built on futures and callback modes: `WGPUFuture`, `WGPUCallbackMode_{WaitAnyOnly, AllowProcessEvents, AllowSpontaneous}`, `wgpuInstanceWaitAny`, `wgpuInstanceProcessEvents`. `WGPUCallbackMode_AllowSpontaneous` callbacks can fire "at an arbitrary time on an arbitrary thread", and re-entrant calls into the API from such callbacks are undefined behaviour (header doc comments). Timed `WaitAny` (`timeoutNS > 0`) is an opt-in instance feature.
- Strings use `WGPUStringView`; chained structs use `sType`. Surface creation uses `sType` chain members per platform: Metal layer, Windows HWND, Xlib, Wayland, Android native window, XCB (`WGPUSType_SurfaceSource*` in `webgpu.h`). There is **no canvas/browser surface source in the core header** (grep of `webgpu.h`); the browser path is handled by the emdawnwebgpu implementation (section 3). Exact canvas surface type name not verified.
- Implementations listed by the README: Dawn, Emdawnwebgpu, wgpu-native. The README states "wgpu-native does not yet implement the stable version of this header. Contributions needed!" (see section 3 for how this sits against wgpu-native's own changelog).

### Dawn

- https://github.com/google/dawn (mirror of https://dawn.googlesource.com/dawn): "the C++ WebGPU implementation used in Chromium". Daily tagged releases (latest seen `v20261209.214942`, 2026-12-10 (API)). Pushed 2026-12-10. License field reports NOASSERTION in the GitHub API; Dawn is BSD-3-Clause-style in practice but **not verified** from the LICENSE file.
- Dawn backends and the surface set are not verified in this document. Not verified: whether Dawn ships prebuilt native binaries usable from NuGet (the releases seen are tagged source/package releases; see emdawnwebgpu below).

### wgpu-native

- https://github.com/gfx-rs/wgpu-native: C bindings over the Rust wgpu (wgpu-core). Licenses MIT/Apache-2.0 (README says dual-licensed; GitHub API reports Apache-2.0).
- Latest release `v29.0.1.1` (2026-06-23); previous `v29.0.0.0` (2026-04-10), `v27.0.4.1` (2026-04-08), `v27.0.4.0` (2025-12-23) (API). Version scheme tracks the wgpu crate major (v29 = wgpu 29). Upstream wgpu itself is at v31.0.1 (2026-12-05) (API), so the latest wgpu-native release lags upstream wgpu by two majors. Trunk was pushed 2026-12-07 and its CHANGELOG has an "Unreleased" section.
- Prebuilt binaries: "Automated 32 and 64-bit builds for MacOS, Windows and Linux" as GitHub release assets (README). MSRV 1.87; MSRV bumps are "considered breaking changes".
- Its bindings use `ffi/webgpu-headers/webgpu.h` plus wgpu-specific extension items in `ffi/wgpu.h` (README). Extensions (for example `WGPUNativeFeature_*`, `WGPUNativeLimits`) are wgpu-specific and change between releases (CHANGELOG v29.0.0.0 / v29.0.1.1 shows moves between `wgpu.h` and `webgpu.h` and renames). The README note that it does not implement the "stable" header sits alongside changelog entries moving items into the standard header; the current conformance level is not verified.
- No browser/Wasm path: wgpu-native is a native library (the README lists Windows, macOS, Linux builds).

## 3. Browser: emdawnwebgpu and JS interop

### emdawnwebgpu (webgpu.h to browser WebGPU)

Source: https://dawn.googlesource.com/dawn/+/refs/heads/main/src/emdawnwebgpu/pkg/README.md and `src/emdawnwebgpu/README.md` (main, read 2026-12-10).

- "Dawn's implementation of webgpu.h for Emscripten (on top of the WebGPU JS API)"; fork of Emscripten's old `USE_WEBGPU`. Works in any WebGPU-capable browser.
- Core `webgpu.h` parts are stable "except for bugfixes (though guarantees are not made)"; Dawn/Emscripten-specific parts and `webgpu_cpp.h` are **not** stable.
- Consumed as an Emscripten port: `--use-port=emdawnwebgpu` (pinned version vendored by Emscripten), or a newer port file from Dawn releases (needs **Emscripten 4.0.10+**), or a local package. Package is text-only (C++ and JS sources). The sources include both C++ and JS; "the JS code cannot be precompiled and must be provided at the final link step". Integrating sources without a port file is unsupported. Closure (`--closure=1`) is recommended for release builds.
- Internals depend on non-public Emscripten pieces (`findCanvasEventTarget`, `runtimeKeepalivePush/Pop`, `ASYNCIFY`, `emscripten_has_asyncify`) and Dawn runs its tests in both asyncify and JSPI configurations (`emdawnwebgpu_tests_asyncify`, `emdawnwebgpu_tests_jspi`, `src/emdawnwebgpu/README.md`).
- Not addressed by the docs: use from non-C/C++ languages; blocking waits (`wgpuInstanceWaitAny` with timeout) in Wasm without Asyncify/JSPI (not verified).

### Evidence that emdawnwebgpu can be linked into .NET WASM

- SkiaSharp's `SkiaSharp.NativeAssets.WebAssembly` 4.157 links emdawnwebgpu into a .NET WASM app. Its MSBuild targets (https://github.com/mono/SkiaSharp/blob/main/binding/SkiaSharp.NativeAssets.WebAssembly/buildTransitive/SkiaSharp.targets, main, 2026-12-10) add the emdawnwebgpu `library_webgpu*.js` files as `Content Kind="js-library"`, add `EmccExportedRuntimeMethod Include="WebGPU"`, and ship the Dawn-style port. Per dotnet/runtime#138764 (opened 2026-12-05, open) this works on **.NET 11 with Mono** and fails at link on CoreCLR with `undefined symbol: emwgpuDelete`.
- dotnet/runtime#138764 root cause (as reported in the issue, not yet confirmed by maintainers in the thread I read): Mono's link targets (`BrowserWasmApp.targets`) pass `@(Content)` items with `Kind` metadata to emcc as `--js-library`/`--pre-js`; CoreCLR's `BrowserWasmApp.CoreCLR.targets` only reads `@(WasmExtraJSFile)`. Packages hooking the Mono target `_BrowserWasmWriteRspForLinking` have their additions silently dropped on CoreCLR. The issue also names `Uno.WinUI.Composition.WebGpu` (adds `--use-port=` to `EmccExtraLDFlags`) as using that hook. The issue states CoreCLR is the only browser runtime for `net12.0` (12.0.0-alpha.1 SDK in the report).

### .NET WebAssembly runtime status (as of 2026-12-10)

- .NET 11 GA (tag `v11.0.0` and `v11.0.1` exist in dotnet/runtime (API); GA announced 2026-11-10 per InfoQ https://infoq.com/news/2026/11/dotnet-11-release, not independently re-read). .NET 10 is the LTS (same source).
- Per the "What's new in .NET 11 runtime" doc (https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime, updated 2026-12-10, "last updated for the GA release"): CoreCLR-on-WebAssembly is being brought up; "native re-link works for CoreCLR WASM apps" including `NativeFileReference` with a full Emscripten pipeline; WebCIL V1 default for CoreCLR WASM; "NativeAOT publish for WASM" is mentioned (ILC receives package satellites); CoreCLR on WASM now runs the libraries test suite end to end. Browser WASM still uses Mono in .NET 11 (Mono remains for Blazor WASM per the .NET MAUI CoreCLR blog, https://devblogs.microsoft.com/dotnet/dotnet-maui-moves-to-coreclr-in-dotnet-11/, 2026-05-13; claim relayed from a search summary, not directly re-read). Not verified: the support/preview status of NativeAOT-for-WASM and of CoreCLR-WASM in .NET 11 (the doc does not label them GA or preview in the portion I read).
- Static native libs: Blazor/browser-wasm apps link native code into `dotnet.native.wasm` via `NativeFileReference` (objects, `.a`, `.bc`, `.wasm`) using the `wasm-tools` workload (Emscripten-based); prebuilt deps "typically must be built using the same version of Emscripten used to build the .NET WebAssembly runtime" (https://learn.microsoft.com/en-us/aspnet/core/blazor/webassembly-native-dependencies, updated 2026-12-02). Managed callbacks to native must use `[UnmanagedCallersOnly]` static methods; for `[DllImport]` signatures use `IntPtr` instead of `delegate* unmanaged` (dotnet/runtime#56145, as referenced by that doc).

### JS interop path (`[JSImport]` / `[JSExport]`)

Source: https://learn.microsoft.com/en-us/aspnet/core/client-side/dotnet-interop/ (updated 2026-12-02, .NET 11 moniker) and `.../wasm-browser-app` (same date).

- Works in Blazor-free "WebAssembly Browser App" projects (`Microsoft.NET.Sdk.WebAssembly`, `wasm-tools` workload; the `wasmbrowser` template is in the `wasm-experimental` workload and described as "experimental ... developer workflow evolving", while the JS/.NET APIs are supported). Requires `AllowUnsafeBlocks`. .NET 7+.
- Supported marshalling: numerics, string, `JSObject` (proxy), `Task` to `Promise`, `Action`/`Func` as callable JS functions, arrays (copied). `JSObject`, `Exception`, `Task` and `ArraySegment` create a `GCHandle` and a proxy and "carry significant performance overhead". `Span<byte>`/`ArraySegment<byte>` marshal as a zero-copy `MemoryView`, but the doc states a `Span`/`ArraySegment` parameter cannot be used on an imported (JS-side) method ("it isn't possible to import a JS method as a .NET method that has a parameter of `Span` or `ArraySegment`") and a `Span`-backed `MemoryView` is only valid for the duration of the call. In .NET 11, `float[]`, `Span<float>`, `ArraySegment<float>` marshalling was added (.NET 11 runtime what's-new; dotnet/runtime#123642, #123706 closed Jan 2026). There is no documented `JSImport` pointer or raw linear-memory parameter type other than `IntPtr` (Number).
- Threading: a search summary of the runtime docs said JS interop is "currently limited to the main thread even if multi-threading support is enabled"; I did not locate the exact primary page. dotnet/runtime#126438 (open, 2026-04-01) requests keeping the .NET main thread on the browser UI thread when threading is enabled. Treat as not verified.
- Existing proof of the pattern: `NetWasm.IMGUI` (https://github.com/jburman/NetWasm.IMGUI) is a third-party WebGPU C# UI library that submits packed draw data in one zero-copy `[JSImport]` call per frame (`ReadOnlySpan<byte>`), but it runs on a different runtime (NetWasm, https://github.com/zion-sati/NetWasm), not the dotnet/runtime browser-wasm runtime.

## 4. Existing .NET bindings

| Package / repo | Source | State (2026-12-10) |
|---|---|---|
| **Silk.NET.WebGPU** 2.23.0 (+ `.Extensions.Dawn`, `.Extensions.WGPU`, `.Native.WGPU`) | https://github.com/dotnet/Silk.NET, NuGet | 2.23.0 published 2026-01-23, MIT. Prior release 2.22.0 was 2024-11-04. Maintainers say 2.X releases are "ad-hoc when development effort is justified"; all-volunteer team. Repo submodules include `webgpu-headers`, `wgpu-native`, and a Dawn fork (`Beyley/dawn`) (`.gitmodules`). Exact header snapshot used by 2.23.0 not verified. Targets netstandard2.0/2.1, netcoreapp3.1, net5.0, so its generated surface is the pre-.NET-11, pre-stable-header API shape (not verified in detail). Browser/WASM support not documented in the sources I read. |
| **Silk.NET 3.0** | README, "3.0 Bindings Design" proposal | Still "coming"; no 3.0 release exists. The design proposal covers generator-based bindings, function-pointer calls, and discusses non-DllImport mechanisms and a possible JavaScript calling convention as an open design question. README: 2.X investment is limited. |
| **Alimer.Bindings.WebGPU** 1.8.0 | https://github.com/amerkoleci/Alimer.Bindings, NuGet | Published 2026-11-20, MIT, targets `net10.0` and `net11.0`. README says it wraps wgpu-native v27.0.4.0 (README may lag the package). Generated sources (`Commands.cs`, `Structs.cs`, `Enums.cs`, `Handles.cs`) plus handwritten helpers (`WGPUStringView`, `WGPULimits`). Listed in wgpu-native's README bindings list. Browser use not documented. |
| **Evergine.Bindings.WebGPU** 2026.3.31.26 | NuGet | Published 2026-03-31, `net10.0`, no license expression in metadata. Details not read. |
| **WGPU.NET** 0.6.0 | https://github.com/trivaxy/WGPU.NET | Last push 2023-11-10, last NuGet 2023-08-21: stale. |
| wgpu-native README also lists "dotnet/Silk.NET - Raw .NET bindings", "trivaxy/wgpu.NET" and "Alimer.Bindings.WebGPU" as .NET bindings (README, trunk, 2026-12-10). |

- No .NET binding generates from `webgpu.yml` as far as I found (not verified; I did not read each generator).
- None of the above was verified to run under browser WASM.

## 5. Can one binding surface serve both native and browser WebGPU?

Facts that bear on the question:

1. **At the C ABI level, yes by design:** `webgpu.h` is the same header for native Dawn, wgpu-native and, via emdawnwebgpu, the browser (webgpu-headers README, emdawnwebgpu README). A managed binding generated from `webgpu.h` / `webgpu.yml` would use identical P/Invoke or function-pointer signatures on both.
2. **How the symbols are provided differs:** native uses a shared library loaded at runtime (wgpu-native or Dawn binaries). Browser needs the implementation linked into the `.wasm` at build time via Emscripten (`NativeFileReference` + `wasm-tools`, emdawnwebgpu port and its JS library files), since the JS half cannot be precompiled to a `.a` (emdawnwebgpu README). Windowing differs: native uses platform surface sources; the canvas path is emdawnwebgpu-specific.
3. **Toolchain coupling:** emdawnwebgpu needs Emscripten 4.0.10+ for the newest port and a matching Emscripten with the .NET runtime pack for prebuilt statics. Current evidence of the combination working: Mono browser runtime on .NET 11 (SkiaSharp). On the CoreCLR browser runtime, the JS-library/`--use-port` plumbing is a reported gap (dotnet/runtime#138764, open, 2026-12-05).
4. **Alternative without emdawnwebgpu:** `[JSImport]`/`[JSExport]` calls straight into `navigator.gpu` through JS shims (the NetWasm.IMGUI pattern, section 3). That surface is the JS WebGPU API (objects as `JSObject` proxies, promises as `Task`), not `webgpu.h`, so it is a different binding surface from the C one.
5. **Async semantic gap:** WebGPU JS APIs are promise-based (`requestAdapter`, `requestDevice`, buffer map, pipeline creation async); `webgpu.h` models these with futures/callback modes. The header notes spontaneous callbacks can run on any thread; browser callbacks run on the JS event loop.
6. **Native-only extensions:** wgpu-native and Dawn extension features (for example wgpu's `WGPUNativeFeature_*`, immediates, multiview, pipeline cache, per wgpu-native CHANGELOG v29) are not part of the browser feature set.

## 6. Native-AOT / trimming constraints seen in the sources

- `[JSImport]`/`[JSExport]` use Roslyn source generators and require `AllowUnsafeBlocks` (Learn doc, 2026-12-02): consistent with a no-reflection model; not verified for NativeAOT-for-WASM specifically.
- Function-pointer callbacks across the native boundary: use `[UnmanagedCallersOnly]` static methods (Blazor native-dependencies doc). The doc says function pointer types in `[DllImport]` signatures are not parsed on WASM (use `IntPtr`; dotnet/runtime#56145, as cited there).
- Silk.NET 2.X moved from reflection-emit (AdvancedDLSupport/SuperInvoke) to source generators; its 3.0 proposal discusses source-generated, function-pointer-based bindings (3.0 Bindings Design proposal, main branch).

## 7. Could not verify

- Exact `webgpu.h` snapshot or commit used by Silk.NET 2.23.0 and by wgpu-native v29.0.1.1.
- Whether wgpu-native now implements the "stable" `webgpu.h` (README says not yet; CHANGELOG shows migration toward it).
- Dawn's license text (GitHub API reports NOASSERTION) and its prebuilt native distribution for .NET.
- Whether NuGet binaries of Dawn/wgpu-native cover all V1 platforms; only the wgpu-native README statement (Windows, macOS, Linux) was read.
- Status label (GA vs preview/experimental) of CoreCLR-on-WASM and NativeAOT-for-WASM in .NET 11.
- Exact primary doc for "JS interop limited to the main thread" with multithreading enabled.
- The canvas surface type name in emdawnwebgpu's headers.
- caniuse vs MDN BCD/wiki disagreement on Firefox support (resolved here in favour of BCD/wiki).
- Browser support dates (the wiki and BCD give version numbers, not release dates).
