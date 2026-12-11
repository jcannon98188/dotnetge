# .NET 11 WASM execution options (research for engine-architecture/01)

Researched 2026-12-10. Facts and constraints only; no engine recommendation. Every claim carries its source and the source's date or version where the source gave one. The claims fall into three confidence tiers:

- **[1P]** first-party: Microsoft Learn, dotnet/runtime, dotnet/runtimelab, dotnet/core, the installed SDK files.
- **[3P]** third-party, such as an issue in another repo. These are labelled and are not used as the only support for a headline fact.
- **[LOCAL]** verified on this machine against the installed .NET SDK 11.0.100.

The final section lists what could not be verified.

## 0. Where .NET 11 stands

- .NET 11.0.0 shipped 2026-11-10 and 11.0.1 shipped 2026-12-08. It is a Standard Term Support release, supported 2026-11-10 to 2028-11-14. [1P: dotnet/core `release-notes/11.0`](https://github.com/dotnet/core/tree/main/release-notes/11.0)
- The release notes for the preview and RC builds are in `release-notes/11.0/preview/`: preview1 to preview7, rc1, rc2 and rc3.

## 1. Summary table

| Option | Status on .NET 11 GA (2026-12) | Notes |
|---|---|---|
| **Mono `browser-wasm`, interpreter** (default) | Shipping and default | The SDK sets `UseMonoRuntime=true` when unspecified [LOCAL]. |
| **Mono `browser-wasm`, AOT** (`RunAOTCompilation`) | Shipping | Needs the `wasm-tools` workload (Emscripten). AOT apps are about 2x the size of IL apps [1P]. |
| **CoreCLR `browser-wasm`** (interpreter + ReadyToRun) | Opt-in and not default. It "runs the libraries test suite end to end" [1P]. | Opt in with `UseMonoRuntime=false`. Tracking epic #134337 targets .NET 12 for the full story. |
| **NativeAOT for `browser-wasm`** (in dotnet/runtime) | Not usable on .NET 11. The compiler can emit a module from stubs only. Milestone is 12.0. | The 11.0.100 SDK has no `browser-wasm` ILCompiler RID [LOCAL]. |
| **NativeAOT-LLVM** (`dotnet/runtimelab`, `feature/NativeAOT-LLVM`) | Experimental branch, last commit 2026-09-22. Packages are `10.0.0-dev` and no hosted feed is documented. | Separate fork with its own compiler. |

## 2. Mono-based `browser-wasm`

### 2.1 Execution modes
- Without AOT, Blazor WebAssembly runs on an "IL interpreter implemented in WebAssembly with partial JIT runtime support, informally referred to as the Jiterpreter." Because the IL is interpreted, apps "typically run slower" than on a server-side JIT runtime. [1P: Learn, Blazor build tools and AOT, updated 2026-12-02](https://learn.microsoft.com/en-us/aspnet/core/blazor/webassembly-build-tools-and-aot?view=aspnetcore-11.0)
- AOT is enabled with `<RunAOTCompilation>true</RunAOTCompilation>` and is performed **only on publish**, not during development runs. AOT "usually takes several minutes on small projects and potentially much longer for larger projects." [1P: same page]
- AOT costs:
  - "Most AOT-compiled apps are about twice the size of their IL-compiled versions."
  - AOT does not trim managed DLLs. They are kept for reflection metadata and runtime features.
  - [1P: same page]
- `WasmStripILAfterAOT=true` strips IL for most AOT-compiled methods to reduce the `_framework` size. "Not all compiled methods can be trimmed, as some are still required by the .NET interpreter at runtime." [1P: [Learn, Blazor WebAssembly runtime performance, updated 2026-12-02](https://learn.microsoft.com/en-us/aspnet/core/blazor/performance/webassembly-runtime-performance?view=aspnetcore-11.0)]
- The Mono AOT and native-build paths need the Emscripten-based `wasm-tools` workload. [1P: build tools page above]
- Workload state on this dev machine: `dotnet workload list` shows no workloads installed on SDK 11.0.100 [LOCAL].

### 2.2 Future of Mono on browser-wasm
- The .NET 11 MAUI blog (2026-05-13) says "Blazor WebAssembly is not affected. WASM continues to use Mono, and that is not changing in .NET 11." [1P: [devblogs.microsoft.com, MAUI moves to CoreCLR](https://devblogs.microsoft.com/dotnet/dotnet-maui-moves-to-coreclr-in-dotnet-11/)]
- dotnet/runtime epic #134337, "Run WebAssembly applications using CoreCLR" (open, milestone 12.0.0, opened 2026-09-21), lists under its open items: "Mono WebAssembly packs are being removed in .NET 12." It also plans CoreCLR as the default runtime for Debug, Release and CI. [1P: [dotnet/runtime#134337](https://github.com/dotnet/runtime/issues/134337)]
- Consequence: Mono is the shipping option on .NET 11 only. The first-party plan is that .NET 12 has no Mono WASM packs.

## 3. CoreCLR `browser-wasm` (the Mono replacement)

- Design as stated in the Preview 7 notes: "a portable interpreter-plus-R2R model that reuses RyuJIT for ahead-of-time codegen." Preview 6 could start up. Preview 7 ran the libraries test suite end to end. [1P: [dotnet/core preview7 runtime.md](https://github.com/dotnet/core/blob/main/release-notes/11.0/preview/preview7/runtime.md)]
- Opt-in: `UseMonoRuntime=false`. Preview 5 notes: "The browser CoreCLR runtime is opt-in this preview" and "AOT and the native build paths still require the Mono runtime in Preview 5." [1P: [preview5 runtime.md](https://github.com/dotnet/core/blob/main/release-notes/11.0/preview/preview5/runtime.md)]
- GA (2026-12): the installed 11.0.100 WebAssembly SDK still defaults `UseMonoRuntime` to `true`. `Microsoft.NET.Sdk.WebAssembly/Sdk/Sdk.props:18` reads `<UseMonoRuntime Condition="'$(UseMonoRuntime)' == ''">true</UseMonoRuntime>` [LOCAL].
- .NET 11 CoreCLR-WASM changes in the GA "what's new":
  - WebCIL V1 is the default.
  - Native re-link via an Emscripten pipeline works, so custom native code can go in through `NativeFileReference`.
  - Release builds ship minified JS.
  - [1P: [Learn, What's new in .NET 11 runtime, updated 2026-12-10](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime)]
- Known gaps, with fix timing:
  - Open issue #131874, "[browser][CoreCLR] doesn't support PInvoke in custom app/library", milestone 12.0.0. A maintainer said the fix "would only ship in .NET 12 and later"; the runtime side was reported resolved in .NET 12 nightlies on 2026-10-30. The only workaround listed is to stay on Mono. [1P: [dotnet/runtime#131874](https://github.com/dotnet/runtime/issues/131874)]
  - Open issue #138765 (2026-12-05, milestone 12.0.0) reports that on CoreCLR browser-wasm, Mono-only properties such as `WasmEnableThreads` and `RunAOTCompilation` are accepted silently. With `WasmEnableThreads=true`, `Thread.Start` throws `PlatformNotSupportedException`. The issue text describes a `net12.0` build. [1P: [dotnet/runtime#138765](https://github.com/dotnet/runtime/issues/138765)]
  - The CoreCLR-WASM build doc says "This is experimental support and is currently under active development." [1P: [docs/workflow/building/coreclr/wasm.md](https://github.com/dotnet/runtime/blob/main/docs/workflow/building/coreclr/wasm.md)]
- R2R for WASM: a design doc covers partitioning one logical R2R module into a primary and auxiliary wasm modules to reduce initial download and startup. Methods without code yet run through R2R-to-interpreter thunks. It is a design for V1 scope with a "simple implementation for the proof of concept." [1P: [docs/design/features/partitioned-wasm-r2r-modules.md](https://github.com/dotnet/runtime/blob/main/docs/design/features/partitioned-wasm-r2r-modules.md)]
- Preview 7 detail: WASM exception handling moved to the standardized `exnref` proposal (`try_table`/`throw_ref`). RyuJIT gained SIMD lightup for most `PackedSimd` intrinsics and inline P/Invoke. The Emscripten toolchain is 6.0.2 and the runtime is relinked with `-O3`. [1P: preview7 notes above]
- GC: a draft PR (#138027, not merged, NO-MERGE label) says "WebAssembly has no reserve-only memory: the reservation grows linear memory, which is never returned," so GC regions are disabled for WASM there. The same PR adds `browser-wasm64` (memory64/table64) for CoreCLR interpreter and R2R, single-threaded, with no CI lanes yet. [1P: [dotnet/runtime#138027](https://github.com/dotnet/runtime/pull/138027), draft as of 2026-12-10]

## 4. NativeAOT for `browser-wasm`

### 4.1 Official (dotnet/runtime)
- Merged work so far, all milestone 12.0-preview1:
  - #134781 "Build native AOT runtime under Browser/WASI" (merged 2026-09-29).
  - #134210 "Enable building a stubbed NativeAOT WASM CoreLib" (merged 2026-10-15).
  - #137074 "Enable NativeAOT data dehydration on WebAssembly" (merged 2026-11-07).
  - [1P: [#134781](https://github.com/dotnet/runtime/pull/134781), [#134210](https://github.com/dotnet/runtime/pull/134210), [#137074](https://github.com/dotnet/runtime/pull/137074)]
- State per #134210: the stubs let `ilc` compile a WASM module, which "won't link or run yet." Stack unwinding, GC and EH designs "haven't been determined," thunk pool operations and frozen-object-heap virtual memory are stubbed, and only single-threaded browser WASM is targeted. [1P: #134210]
- #134781's review thread listed an open concern, "WASM GC scan omits ExInfo and GCFrameRegistration roots." Treat it as evidence that GC root reporting on WASM was still being worked out when it merged. [1P: #134781]
- The .NET 11 GA notes list only one NativeAOT-WASM item: satellite assemblies from NuGet packages are now passed to ILC and pruned. [1P: What's new in .NET 11 runtime above]
- SDK 11.0.100's `Microsoft.NETCoreSdk.BundledVersions.props` has `ILCompilerRuntimeIdentifiers` lists containing only desktop and server RIDs (win, linux, osx, freebsd and similar). None contains `browser-wasm`, though `browser-wasm` appears in `RuntimePackRuntimeIdentifiers` [LOCAL].
- A third-party issue (ParadiseEngine/ParadiseSamples#10, 2026-11-28) reaches the same conclusion and claims official NativeAOT for the browser is expected in .NET 12. [3P: [issue](https://github.com/ParadiseEngine/ParadiseSamples/issues/10)] This is consistent with the 12.0-preview1 milestones above but is not itself a Microsoft statement.

### 4.2 NativeAOT-LLVM (`dotnet/runtimelab`, branch `feature/NativeAOT-LLVM`)
- Description: "an experimental fork of the Native AOT toolchain that uses LLVM", currently WebAssembly only. The repo is "for experimentation... that may or may not make it into the main dotnet/runtime repo." [1P: [branch README](https://github.com/dotnet/runtimelab/tree/feature/NativeAOT-LLVM)]
- Latest commit on the branch: 2026-09-22 (#3307). [1P: GitHub API]
- Docs on the branch:
  - The compiler now goes from RyuJIT IR to LLVM.
  - "The work is of highly experimental nature."
  - Multithreaded packages are "a work in progress and far from functional."
  - Packages are built locally; there is no hosted feed. Apps reference `Microsoft.DotNet.ILCompiler.LLVM` at version `10.0.0-dev`.
  - Publish is `dotnet publish -r browser-wasm /p:MSBuildEnableWorkloadResolver=false`, with Emscripten for browser (or WASI-SDK for WASI).
  - [1P: [docs/workflow/building/coreclr/nativeaot.md on the branch](https://github.com/dotnet/runtimelab/blob/feature/NativeAOT-LLVM/docs/workflow/building/coreclr/nativeaot.md)]
- Exceptions: the design doc describes a hybrid. The first pass is emulated with a manually maintained virtual unwind stack on a shadow stack. The second pass uses native unwinding, "throwing and catching JavaScript or native WebAssembly exceptions." [1P: [nativeaot-wasm-exception-handling.md](https://github.com/dotnet/runtimelab/blob/feature/NativeAOT-LLVM/docs/design/coreclr/botr/nativeaot-wasm-exception-handling.md)]
- Interop (the only branch doc found): P/Invoke binds lazily on desktop, but "WebAssembly doesn't support this for functions from outside the compiled module", so P/Invokes throw `PlatformNotSupportedException` by default. You must either statically link (`<DirectPInvoke />`, with Emscripten APIs falling under this) or apply `[WasmImportLinkageAttribute]` so the function becomes a wasm import resolved at instantiation. [1P: [docs/using-nativeaot/wasm-interop.md](https://github.com/dotnet/runtimelab/blob/feature/NativeAOT-LLVM/docs/using-nativeaot/wasm-interop.md)]
- A third-party report (same ParadiseSamples issue) says the newest `Microsoft.DotNet.ILCompiler.LLVM` on the `dotnet-experimental` feed is `10.0.0-rc.1.26357.1`. [3P] This is consistent with the branch docs' `10.0.0-dev` and the fact that no net11 build was found, but I did not query the feed myself.

## 5. Threads

- **Mono** is the only runtime with a threaded browser build. It is experimental. The tracking issue #68162 "[tracking] Experimental WebAssembly multithreading support" is open with milestone "Future." [1P: [#68162](https://github.com/dotnet/runtime/issues/68162)]
- Enabling it: `WasmEnableThreads=true`; "disabled by default and needs a separate runtime build." The server must send the `Cross-Origin-Opener-Policy` and `Cross-Origin-Embedder-Policy` headers. `[JSImport]`/`[JSExport]` calls stay on the main thread. Blocking calls such as `Task.Wait` or `Monitor.Enter` "are not supported in browsers." [1P: [docs/workflow/wasm-features.md](https://github.com/dotnet/runtime/blob/main/docs/workflow/wasm-features.md), main branch, which already mentions .NET 12 behavior]
- The design doc calls it "experimental support for multi-threading." Multithreaded reference assemblies ship in a separate package, `Microsoft.NET.WebAssembly.Threading`. Waits on the DOM thread "may spin and can delay rendering." JS objects have web-worker affinity, so DOM objects, WebSockets and their promises cannot cross workers. A worker used for JS interop "has a user-managed lifetime." [1P: [docs/design/features/wasm-threads.md](https://github.com/dotnet/runtime/blob/main/docs/design/features/wasm-threads.md)]
- Web platform requirement: `SharedArrayBuffer` needs a secure context that is cross-origin isolated (`crossOriginIsolated`). Without the two headers, `postMessage` of a `SharedArrayBuffer` throws. [1P: [MDN SharedArrayBuffer](https://developer.mozilla.org/en-US/docs/Web/JavaScript/Reference/Global_Objects/SharedArrayBuffer)]
- **CoreCLR browser-wasm** has no working threads on .NET 11. `WasmEnableThreads` sets the feature switch but `Thread.Start` throws `PlatformNotSupportedException` (issue #138765 above).
- **NativeAOT** browser-wasm targets single-threaded only (#134210). NativeAOT-LLVM multithreading is "far from functional" per its docs.
- Related: `wasm64` CoreCLR is "single-threaded" only (#138027).

## 6. SIMD and exception handling

- Mono: SIMD "enabled by default," toggled with `WasmEnableSIMD`. Wasm exception handling is also on by default (`WasmEnableExceptionHandling=false` disables it). [1P: wasm-features.md above, and Learn pages above]
- CoreCLR browser-wasm: Preview 7 notes say RyuJIT "gained SIMD lightup for most `PackedSimd` intrinsics" and EH moved to the standardized `exnref` form. Issue #138765 mentions "existing SIMD and exception-handling errors" in the CoreCLR pack, which I read as these being required rather than optional. I did not verify this directly.
- .NET 11 runtime SIMD API additions (`Vector128/256/512<T>` lane APIs, such as `Zip`/`Unzip`) are general runtime features. This research did not establish which ones lower to wasm SIMD. [1P: Learn, What's new in .NET 11 runtime]
- Browser feature-support matrix (SIMD, exnref EH, threads, memory64): not collected. Check [webassembly.org/features](https://webassembly.org/features/) (its table loads client-side and could not be read here). The WebAssembly `exnref` EH requirement is stated in the .NET CoreCLR wasm doc: running under Node needs `--experimental-wasm-exnref` [1P: docs/workflow/building/coreclr/wasm.md].

## 7. GC and memory limits

- **Mono**:
  - `EmccMaximumHeapSize` defaults to 2,147,483,648 bytes. Safari on iOS may refuse that.
  - The docs recommend 256-512 MB for desktop browsers, call over 1 GB "needs thorough testing," and call over 2 GB experimental.
  - `EmccInitialHeapSize` must be a multiple of 16384.
  - [1P: wasm-features.md above]
  - Open issue #136152 (2026-10-20, no milestone, no maintainer reply): each 16 KB GC major heap block takes about 2x its size in linear memory. In the reporter's app, 1,031 MB of linear memory held a 390 MB managed peak (interpreted) and 1,704 MB held 640 MB (AOT). "Linear memory never shrinks and is capped at 2 GB." The runtime aborts when it hits the cap. [1P: [#136152](https://github.com/dotnet/runtime/issues/136152)] The numbers come from one user's app, not a benchmark.
- **CoreCLR browser-wasm**: GC regions are disabled on WASM in the wasm64 draft PR because wasm cannot reserve address space without growing linear memory. Linear memory "never shrinks." [1P: #138027]
- **NativeAOT browser-wasm**: GC design "undetermined" in #134210. [1P]
- Wasm linear-memory behavior is a platform fact: memory can grow but cannot be returned. Both the Mono issue and the CoreCLR PR state it, and I did not separately look up the WebAssembly spec.

## 8. Startup, download size and trimming

- Assemblies ship as WebCIL `*.wasm` (`WasmEnableWebcil=false` produces PE `*.dll`). Publish emits `.gz` and `.br`, and the server must send the right `Content-Encoding`. [1P: wasm-features.md]
- Trimming: `PublishTrimmed=true` with `TrimMode=full`. The doc warns "Reflection, serialization, and dependency injection can break" and recommends JSON source generation. [1P: wasm-features.md]
- Runtime relinking on publish trims unused runtime code. "The size reduction is particularly dramatic when disabling globalization." [1P: Learn, runtime performance page]
- Preview/prefetch of `dotnet.boot.js` and runtime files is recommended, with a caution that too many prefetches can slow startup. [1P: wasm-features.md]
- R2R/CoreCLR startup work (partitioned modules, lazy R2R loading, PGO, size and startup reduction) is listed as planned in #134337. [1P]
- **No current first-party hello-world download-size or startup-time numbers were found** for Mono interpreter, Mono AOT, or CoreCLR. The only figures located are:
  - A .NET 8 preview-5 issue that reported `dotnet.native.wasm` at 2.8 MB [3P: [dotnet/runtime#87617](https://github.com/dotnet/runtime/issues/87617), per search snippet; not opened].
  - A third-party .NET 11 app that reported `dotnet.native.wasm` at 5.9 MB on the wire [3P, per search snippet; not opened].
  - Both are stale or app-specific and should not be relied on. Measuring a real build is the way to get numbers.

## 9. Managed-to-browser interop

### 9.1 `[JSImport]` / `[JSExport]` (Mono; documented as .NET WebAssembly interop)
- `[JSImport]` imports methods of globally accessible objects (it is "limited to importing methods of globally-accessible objects"), with a module name as the second parameter for JS modules. Marshalling is source-generated. Marshalled types include `Action`/`Func` passed as callable JS functions, JS and .NET object references as proxies, and `Promise` to `Task`. [1P: [Learn, JSImport/JSExport interop, updated 2026-12-02](https://learn.microsoft.com/en-us/aspnet/core/client-side/dotnet-interop/?view=aspnetcore-11.0)]
- Cost notes from the same page: `JSObject`, `Exception`, `Task` and `ArraySegment` "create `GCHandle` and a proxy" and "carry significant performance overhead." Marshalling an array copies it. `Span` and `ArraySegment` marshal as a `MemoryView` without copying, but a `MemoryView` is valid only for the duration of the call, you cannot import a JS method taking a `Span`, and you cannot export one returning a `Span`. `Int64` maps to `BigInt`.
- .NET 11 notes `float[]`, `Span<float>` and `ArraySegment<float>` are "marshaled more directly across JavaScript boundaries." [1P: What's new in .NET 11 runtime]
- Whether `[JSImport]`/`[JSExport]` works fully on CoreCLR browser-wasm in .NET 11 was not verified. The CoreCLR epic lists "JS interop" under SDK work (#121511 stage 3, closed 2026-08-11 by a maintainer as "mostly done"). Remaining gaps tracked there are the debugger and unit tests. [1P: [#121511](https://github.com/dotnet/runtime/issues/121511)]

### 9.2 Native P/Invoke and function pointers (Mono)
- Native code can be linked into `dotnet.wasm` through `NativeFileReference` items (`.o`, `.a`, `.bc`, `.wasm`, or C sources) and called with `[DllImport]`. This needs the build tools workload. Prebuilt dependencies "typically must be built using the same version of Emscripten used to build the .NET WebAssembly runtime." [1P: [Learn, Blazor WebAssembly native dependencies, updated 2026-12-02](https://learn.microsoft.com/en-us/aspnet/core/blazor/webassembly-native-dependencies?view=aspnetcore-11.0)]
- Native-to-managed callbacks: mark static methods `[UnmanagedCallersOnly]`, and the `[DllImport]` signature "must use a function pointer... rather than a delegate type." On the managed side, use `IntPtr` instead of `delegate* unmanaged<...>` in the `[DllImport]` signature because parsing function-pointer types in signatures is not supported (dotnet/runtime#56145). [1P: same page]
- Preview 7 bug-fix list includes `[UnmanagedCallersOnly]` exports with more than 8 arguments (Mono/wasm) and reverse P/Invoke thunk keys (CoreCLR + Mono). [1P: preview7 runtime.md]
- Preview 5: "WASM RyuJIT can now generate code for reverse P/Invoke and `UnmanagedCallersOnly` paths" on CoreCLR. [1P: preview5 runtime.md]
- Raw wasm imports (calling a host-provided function without JS marshalling) exist in documented form only for NativeAOT-LLVM: `[WasmImportLinkage]` on a P/Invoke (section 4.2). The Mono docs found describe `[JSImport]` or Emscripten-linked native code instead. I found no first-party doc for equivalent raw wasm imports on Mono or CoreCLR.
- Whether `UnmanagedCallersOnly` method exports can be called directly from JS (without `[JSExport]`) on any of these runtimes was not established.

## 10. Facts relevant to the standing constraints (no design inference intended)

- Trim-safe, reflection-free requirement: on .NET 11 Mono browser-wasm, AOT keeps full managed DLLs "for reflection metadata" (no trimming under AOT) while `WasmStripILAfterAOT` strips IL for most methods. NativeAOT trims by construction but is not available for the browser on .NET 11.
- JIT-free requirement: Mono browser-wasm has no true JIT. It uses an interpreter (with the partial "Jiterpreter") or AOT. CoreCLR browser-wasm uses an interpreter plus R2R. NativeAOT has no interpreter.
- Version horizon: Mono WASM packs are planned for removal in .NET 12 (#134337). .NET 11 is STS and goes out of support 2028-11-14. A decision should account for the .NET 12 runtime change, not only the .NET 11 default.
- WASM-adjacent .NET 11 detail relevant to future non-JIT targets: NativeAOT interface dispatch and "cached interface dispatch on non-JIT platforms" were improved. [1P: What's new in .NET 11 runtime]

## 11. Could not verify / open items

1. Hello-world and typical-game download sizes and startup times for Mono-interp, Mono-AOT and CoreCLR-R2R on .NET 11. No first-party measurements were found.
2. The two third-party size figures (section 8) were taken from search snippets and the pages were not opened.
3. Browser support matrix for wasm SIMD, exnref EH, threads and memory64. The webassembly.org table did not render in the fetch.
4. Whether `[JSImport]`/`[JSExport]` and `[DllImport]` into app-supplied native code work end to end on CoreCLR browser-wasm in .NET 11. #131874 says the fix ships in .NET 12.
5. Whether `[UnmanagedCallersOnly]` exports can be called directly from JS without `[JSExport]` on any runtime.
6. GC type and stack scanning behavior on Mono wasm (conservative or precise), beyond the memory-overhead issue.
7. The final contents of #134337's checklist. The rendered page did not show which items are checked.
8. A NativeAOT-LLVM build for .NET 11. None was found and the feed was not queried directly.
9. `docs/workflow/wasm-features.md` is the main-branch doc and already references .NET 12 behavior such as `WasmEnableIntegrityCheck`. Property defaults there may differ from the 11.0 GA runtime.
10. Mono WASM, CoreCLR WASM and NativeAOT state was read from issues and docs dated up to 2026-12-10. Fast-moving items (#138027 draft, #138765 open) can change.
