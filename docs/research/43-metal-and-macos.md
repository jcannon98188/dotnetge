# Metal and macOS facts: managed Metal access, MSL delivery and NativeAOT on macOS (research for engine-architecture/43)

Researched 2026-12-14. Facts and constraints only; no recommendation. Every claim names its source and the version or date it was read at. Anything not confirmed from a primary source is marked **[unverified]** or **[inferred]** and is listed in "Not verified / gaps" at the end. This file extends `docs/research/03-vulkan-dx12-bindings.md` (branch `research/vulkan-dx12-bindings`), which covers Metal at a high level; it does not redo that work.

Standing constraints (from ADR 0008, 0009, 0016 and `GLOSSARY.md` on committed `main`): the RHI is shaped like WebGPU; Metal is "not precluded" as a native Backend with MSL as a shader format; Safari/macOS is not a V1 target because nobody on the project can test it; the MSL backend of the shader compiler is "later" and "MSL blobs are text or `.metallib`, decided with the macOS work" (ADR 0009); the managed code must be NativeAOT-friendly (function pointers, no reflection). Nobody on the project has a Mac, so none of the below was run locally; everything is from documentation, source and metadata.

**Source-availability note.** ADR 0022 (Features and Limits) and ADR 0027 (CI) are not in committed `main`, so they could not be read. Comparisons against "Features and Limits" below use the vocabulary in ADR 0008/0009 and `GLOSSARY.md` (Baseline = WebGPU default limits and required formats; Features and Limits above Baseline; Requirements) and are therefore **[inferred]** against the real ADR 0022 text.

## 1. Short answer

- **Managed access routes exist at three levels.** Raw `objc_msgSend` with a function pointer cast per signature is what the NativeAOT-flagged binding Metal.NET does; the source-generated `[LibraryImport]` overload approach is what SharpMetal does; Apple's own metal-cpp is C++ only (header-only, Apache-2.0). Microsoft's `dotnet/macios` exposes Metal (including Metal 4 types) but only for Apple target frameworks that need workloads. No Silk.NET or TerraFX Metal package was found.
- **Both community Metal bindings are MIT.** SharpMetal last committed 2025-11-19 (NuGet 1.1.0); Metal.NET (net10.0 only, `IsAotCompatible=true`) was created 2026-02-17 and last published 3.0.0 on 2026-11-13, with 12 GitHub stars.
- **MSL can be delivered as source or as a `.metallib`.** Source goes through `makeLibrary(source:options:)` (compile to Metal IR on device, then a GPU compile); a `.metallib` is built by Apple's command-line tools, and Apple states a Windows-hosted version of those tools exists, so a Mac is not stated to be required to build one. Licence and redistribution terms of those tools are not stated on the pages read.
- **MSL 4.1 is a C++17 dialect** with no exceptions, `new`/`delete`, `virtual`, or C++ standard library; it has SIMD reductions (Apple7+), 64-bit atomics (Apple9, with a footnote for Apple8), mesh shading (Apple7+) and `-fmetal-math-mode=fast` as the default.
- **SDL3 supports a Metal view** (`SDL_WINDOW_METAL`, `SDL_Metal_CreateView`); the create/destroy/layer calls, window calls and event pumping are main-thread only. That fits ADR 0016's rule that the Game runs on one thread (the main thread on desktop).
- **NativeAOT is documented for macOS x64/arm64 and iOS arm64** since .NET 9, requires the Xcode Command Line Tools, and does not support cross-OS compilation, so a macOS binary must be built on a Mac.
- **Notarised distribution needs an Apple Developer account**; NativeAOT apps need no JIT entitlement.
- **MoltenVK is deprecated by Khronos** (community best-effort); Khronos points to KosmicKrisp (macOS 26+, Apple Silicon only) for Apple Silicon.
- **GitHub-hosted macOS runners exist for arm64 and Intel, free for public repos on standard runners.** No first-party statement was found that they expose a usable Metal GPU **[unverified]**.

## 2. Managed access to Metal

### 2.1 The routes

| Route | What it is | Source (read 2026-12-14) |
|---|---|---|
| ObjC runtime from managed code | `objc_getClass`, `sel_registerName`, `objc_msgSend` called through a per-signature function-pointer cast (`delegate* unmanaged`) or through `[LibraryImport(EntryPoint="objc_msgSend")]` overloads. ObjC blocks are built by hand (`_NSConcreteGlobalBlock` plus an unmanaged function pointer). | Metal.NET and SharpMetal source (below) |
| `ObjectiveCMarshal` | `System.Runtime.InteropServices.ObjectiveC.ObjectiveCMarshal`: `Initialize`, `CreateReferenceTrackingHandle`, `SetMessageSendCallback`, `SetMessageSendPendingException`, `GetOrCreateReferenceTrackingMemory`. `[SupportedOSPlatform("macos")]` (ios, tvos, maccatalyst in later moniker blocks); not CLS-compliant. The page does not say how it behaves under NativeAOT **[unverified]**. | https://learn.microsoft.com/dotnet/api/system.runtime.interopservices.objectivec.objectivecmarshal (updated 2026-09-09) |
| metal-cpp | Apple's header-only C++ wrapper over the ObjC API. Apache-2.0, C++17, one `.cpp` must define the `*_PRIVATE_IMPLEMENTATION` macros; changelog goes to macOS/iOS 27.0.1; headers identical across iOS/macOS/tvOS. Not a .NET binding; a managed project could only reach it through a C shim. | https://github.com/apple/metal-cpp |
| `dotnet/macios` ("Xcode and .NET for macOS/iOS") | Microsoft-maintained bindings. Learn lists the `Metal` namespace for net-macos, net-ios, net-maccatalyst and net-tvos monikers 26.x-27.x, including MTL4 types. | https://learn.microsoft.com/dotnet/api/metal ; https://github.com/dotnet/macios |
| Community bindings | SharpMetal, Metal.NET (table below). | GitHub and NuGet pages below |

### 2.2 Binding comparison

| Binding | Licence | Maintenance (as of 2026-12-14) | Targets and AOT notes |
|---|---|---|---|
| SharpMetal (IsaacMarovitz) | MIT | Last commit 2025-11-19; NuGet 1.1.0 published 2025-11-02; 23 NuGet versions; no GitHub releases; 98 stars | net8.0/net9.0, x64 and ARM64 platforms. Uses `[LibraryImport]` overloads of `objc_msgSend`. `Block.cs` uses `Marshal.GetFunctionPointerForDelegate(Delegate)`. Generated from the metal-cpp headers (SharpMetal.Generator). No `IsAotCompatible` property seen. NativeAOT compatibility **[unverified]**. |
| Metal.NET (qian-o) | MIT per the GitHub licence field (the NuGet licence expression is blank; a LICENSE file is packed) | Repo created 2026-02-17; NuGet 3.0.0 published 2026-11-13; 31 versions; last push 2026-11-13; 12 stars | net10.0 only; `IsAotCompatible=true`. An internal `ObjectiveC` class caches `objc_msgSend` via `NativeLibrary.GetExport` and casts it to `delegate* unmanaged<...>` per signature; `NativeBlock` uses `_NSConcreteGlobalBlock` plus a `GCHandle`. Covers Metal 4 and MetalFX. |
| dotnet/macios | MIT ("Xamarin SDK ... The MIT License", .NET Foundation Contributors); the GitHub licence field shows NOASSERTION | Active: last push 2026-12-15; release `dotnet-11.0.1xx-xcode27.2.11078` on 2026-12-09 | Apple TFMs only; requires workloads. The README states neither Mac/Xcode requirements nor a NativeAOT position. Trim/AOT status of its Metal binding **[unverified]**. |
| Silk.NET | MIT | v2.23.0 (2026-01-22); limited investment | No Metal package found. |
| TerraFX.Interop.Vulkan | MIT | v1.4.328.1 (2025-10-25) | Vulkan only; NuGet `terrafx.interop.apple` and `silk.net.metal` returned HTTP 404. |
| metal-cpp (Apple) | Apache-2.0 | Tracks OS releases | C++ only. |

Sources (all read 2026-12-14): https://github.com/IsaacMarovitz/SharpMetal ; https://www.nuget.org/packages/SharpMetal ; https://github.com/qian-o/Metal.NET ; https://www.nuget.org/packages/Metal.NET ; https://github.com/dotnet/macios ; https://github.com/dotnet/macios/blob/main/LICENSE ; GitHub REST API metadata for each repository; https://github.com/dotnet/Silk.NET ; https://github.com/TerraFX/terrafx.interop.vulkan.

Notes:
- The two community bindings differ in mechanism, not just maintenance: SharpMetal goes through `Marshal.GetFunctionPointerForDelegate` for blocks, which is a runtime delegate-to-pointer marshalling path; Metal.NET's `NativeBlock` uses `_NSConcreteGlobalBlock` plus a `GCHandle` and an unmanaged function pointer, with no delegate marshalling seen. The "NativeAOT friendly" reading of both is **[inferred]** from source, not from a NativeAOT test run.
- Metal.NET is a young, single-author project with 12 stars; SharpMetal's last commit is about 13 months before the read date.

## 3. MSL delivery and toolchain

### 3.1 Two delivery paths

| Path | Facts | Source |
|---|---|---|
| Runtime source compile | `MTLDevice.makeLibrary(source:options:)`, available since macOS 10.11 and iOS 8. The source may only import the Metal default library (no include search path). Source strings compile to Metal IR on the device, then Metal compiles the IR to a GPU binary, so there are two compile stages at run time. | https://developer.apple.com/documentation/metal/mtldevice/makelibrary(source:options:) ; https://developer.apple.com/documentation/metal/metal-libraries ; https://developer.apple.com/documentation/metal/mtlcompileoptions |
| Precompiled `.metallib` | Built offline with `xcrun -sdk macosx metal -c`, `metal-ar`, and `metal -o X.metallib`. A `.metallib` holds Metal IR (GPU-independent bytecode); Metal compiles it to a GPU binary at load or pipeline-creation time. | https://developer.apple.com/documentation/metal/building-a-shader-library-by-precompiling-source-files ; https://developer.apple.com/documentation/metal/metal-libraries |
| Binary archives | Ship GPU-specific compiled binaries to skip the final GPU compile. | https://developer.apple.com/documentation/metal/metal-binary-archives |

All Apple pages read 2026-12-14.

### 3.2 Needing Xcode or a Mac

- The `metal` command-line tools normally come with Xcode (`xcrun`). The Apple tools page states "The Metal command-line tools for Windows use the same options and arguments as their macOS counterparts", and says the Windows-hosted tools, headers and libraries build shaders for iOS, macOS and tvOS. https://developer.apple.com/metal/tools/ (read 2026-12-14).
- The pages read state no licence or redistribution terms for the Windows tools (can they run in CI or be bundled in an engine toolchain). **[unverified]**
- Metal shader converter converts DXIL to a `.metallib` (`metal-shaderconverter shader.dxil -o shader.metallib`); it needs macOS 13 plus Xcode 15, or Windows 10 plus Visual Studio 2019; its output needs Argument Buffers Tier 2 and macOS 14 / iOS 17 or later; it ships a `libmetalirconverter` C API (`IRCompilerCreate`, `IRObjectCreateFromDXIL`, ...), also available on iOS since 3.1; version 4.0 is labelled beta. No licence or redistribution terms are stated on the page. https://developer.apple.com/metal/shader-converter (read 2026-12-14).
- Runtime source compile needs neither Xcode nor a Mac at build time, but it needs the shader text to be valid MSL, which this project would have to generate (ADR 0009: MSL backend "later").

### 3.3 Start-up cost

Apple documents only the structure (source -> IR -> GPU binary at run time; `.metallib` skips the first stage; binary archives skip the second). No measured figure for `newLibraryWithSource` versus a prebuilt library was found in Apple's documentation. **[unverified]** (Apple pages above, read 2026-12-14.)

### 3.4 MSL feature set

Metal Shading Language Specification 4.1 (dated 2026-06-04), https://developer.apple.com/metal/Metal-Shading-Language-Specification.pdf, read 2026-12-14:
- C++17-based since Metal 4 (C++14 earlier).
- Restrictions: no `dynamic_cast`, `typeid`, `new`/`delete` (placement new from 4.1), `noexcept` operator, `goto`, `thread_local`, `virtual`, derived classes, exceptions, or the C++ standard library.
- Lambdas from Metal 3.2; recursion in compute from Metal 2.4; function pointers from Metal 2.3; `atomic<ulong>` from Metal 2.4; `atomic<float>` from Metal 3; argument buffers from Metal 2.
- Default `-fmetal-math-mode=fast` (assumes no NaN or infinity); `-fmetal-math-fp32-functions` defaults to fast; `-fno-fast-math` is the safe setting. Floating-point exceptions are disabled.
- Normalised device coordinates are left-handed, z in 0..1, lower-left origin; texture and viewport origin is top-left.
- Metal 4.1 adds memory order for barriers and atomics.

Metal Feature Set Tables (dated 2026-10-23), https://developer.apple.com/metal/Metal-Feature-Set-Tables.pdf, read 2026-12-14. GPU families run Apple2 to Apple11 (M1 = Apple7, M2 = Apple8, M3/M4 = Apple9, M5 = Apple10, M6 = Apple11; the mapping of chips to families is from the same PDF):

| Feature | Lowest family |
|---|---|
| Function specialisation | Apple2 |
| Dual-source blending | Apple2 |
| Indirect draw and dispatch | Apple3 |
| Read/write textures in functions; cube map arrays | Apple4 |
| Argument buffers tier 2; array of textures (write) | Apple6 |
| SIMD reductions; mesh shading; floating-point atomics; primitive ID and barycentrics | Apple7 |
| 64-bit atomics | Apple9 (footnote: Apple8 supports 64-bit atomic min/max on `ulong`) |
| BC texture formats | Apple9 (footnote 2: some Apple7/Apple8 iPad devices support BC; footnote 5: all Apple7 macOS devices support sparse depth/stencil) |

Limits table: the PDF text extraction is garbled, so only parseable rows are quoted, and the per-family column mapping is **[inferred]**. Visible values include: 2D texture maximum 8192 px in the first column, rising to 16,384 and 32,768 px; total threadgroup memory 16,352 B (Apple2), 16 KB, then 32 KB; 8 colour attachments; buffer argument table entries 31, 96, or 128 depending on family; `setBytes` inline data limit 4 KB (also in https://developer.apple.com/documentation/metal/mtlcomputecommandencoder/setbytes(_:length:index:) , read 2026-12-14). `MTLDevice.maxBufferLength` is at least 256 MB (https://developer.apple.com/documentation/metal/mtldevice/maxbufferlength).

### 3.5 MSL versus WGSL and the Features/Limits (ADR 0008/0009 vocabulary, **[inferred]** against ADR 0022)

- WGSL (CRD 2026-11-28, https://www.w3.org/TR/WGSL/, partly read): enable extensions `f16`, `clip_distances`, `dual_source_blending`, `subgroups`, `primitive_index`, `subgroup_size_control`; language extensions include `readonly_and_readwrite_storage_textures`, `packed_4x8_integer_dot_product`, `immediate_address_space` (immediate data maximum 64 bytes). 64-bit atomics were not confirmed in the text read. **[unverified]**
- WebGPU (CRD 2026-11-16, https://www.w3.org/TR/webgpu/, truncated read): default limits confirmed only for `maxTextureDimension2D`=8192, `maxBindGroups`=4, `maxStorageBuffersPerShaderStage`=8, `maxSampledTexturesPerShaderStage`=16, `maxSamplersPerShaderStage`=16. The `GPUFeatureName` enum has 25 entries, including `shader-f16`, `subgroups`, `texture-compression-bc`, `depth-clip-control`, `indirect-first-instance`, `timestamp-query`, `dual-source-blending`, `clip-distances` and `primitive-index`.
- Side by side, from the two sources only: Metal 8192 px 2D textures in the smallest family equals the WebGPU default; subgroup/SIMD reductions need Apple7 (M1+); BC compression is Apple9 on the table (with iPad footnotes), so a BC-requiring Feature would not be uniformly available on Apple GPUs; dual-source blending is Apple2+; `f16` in MSL is `half`. A feature-by-feature WGSL-to-MSL mapping beyond this was not compiled. **[gap]**
- Floating point: MSL defaults to fast-math; ADR 0009's guarantee is "behaves the same within WGSL's floating-point accuracy". `-fno-fast-math` is the documented safe setting; accuracy bounds were not compared. **[unverified]**
- ADR 0009 says the RHI has no override/specialisation constants in V1; Metal function specialisation exists from Apple2, so a later addition would not be blocked by the hardware table.
- WebGPU implementation status wiki: Safari WebGPU is on by default in macOS/iOS/visionOS 26; Chromium and Firefox use Dawn/wgpu. https://github.com/gpuweb/gpuweb/wiki/Implementation-Status (read 2026-12-14). No Metal-specific content there.

## 4. Windowing: SDL3 and the Platform Layer contract

Source: SDL `release-3.4.22` (2026-12-01, Zlib licence), headers and docs at https://github.com/libsdl-org/SDL/blob/release-3.4.22/ : `include/SDL3/SDL_metal.h`, `SDL_video.h`, `SDL_init.h`, `SDL_events.h`, `SDL_system.h`, `docs/README-ios.md`, `README-macos.md`, `README-main-functions.md`. Read 2026-12-14.

- `SDL_WINDOW_METAL` requests a Metal-capable window; creating a window with it on an OS without Metal fails.
- `SDL_Metal_CreateView`, `SDL_Metal_DestroyView` and `SDL_Metal_GetLayer` are main-thread only. `CreateView` returns an `NSView`/`UIView` handle; on macOS it does not associate an `MTLDevice` with the layer (the caller creates the device and sets `CAMetalLayer.device`). If `CreateView` was called after `SDL_CreateWindow`, `DestroyView` must be called before `SDL_DestroyWindow`. `CAMetalLayer`: https://developer.apple.com/documentation/quartzcore/cametallayer.
- Window calls such as `SDL_SetWindowSize` and `SDL_PumpEvents` are main-thread only; `SDL_INIT_VIDEO` should be initialised on the main thread. `SDL_IsMainThread` and `SDL_RunOnMainThread(callback, userdata, wait_complete)` exist. On Apple platforms the main thread is the one running `main()`.
- Native handles via properties: `SDL_PROP_WINDOW_COCOA_WINDOW_POINTER`, `SDL_PROP_WINDOW_COCOA_METAL_VIEW_TAG_NUMBER`, `SDL_PROP_WINDOW_UIKIT_WINDOW_POINTER`, `SDL_PROP_WINDOW_UIKIT_METAL_VIEW_TAG_NUMBER`.
- macOS needs `NSHighResolutionCapable=YES` for a high-DPI canvas; use the high-pixel-density window flag and `SDL_GetWindowSizeInPixels` for the drawable size. SDL docs: deploy to macOS 10.13+; build with Xcode 12.2 / SDK 11+; the app is a Cocoa app; the working directory is "/" when launched from Finder.
- iOS: ship `SDL3.xcframework`; return from `main` and use `SDL_SetiOSAnimationCallback`, or use main callbacks (`SDL_MAIN_USE_CALLBACKS`: `SDL_AppInit`, `SDL_AppIterate`, `SDL_AppEvent`, `SDL_AppQuit`), which run on the main thread. `README-ios` states Intel Macs cannot cross-compile for Apple Silicon. iOS "would rather you return from main() immediately" (`README-main-functions.md`), i.e. the OS owns the loop.

What ADR 0016's contract would need from a macOS/iOS Platform Layer (the contract is: data-in per frame as Frame Request, Input Batch and Surface description with native handles, physical size, scale, refresh-rate hint, safe-area insets and generation; recorded Platform Commands out; the Game is called from one thread only, the main thread on desktop; the layer interface is a public SPI so macOS and mobile layers can exist out of tree; the layer owns the loop). The following is **[inferred]** by comparing that text with the SDL facts:
- Surface description already carries "native handles", scale and safe-area insets, which map to the Cocoa/UIKit handles and pixel-density facts above.
- macOS desktop: the main-thread rule matches the "Game called from one thread, main on desktop" rule. Window creation, view creation/destruction and event pumping all being main-thread-only means any worker-thread rendering must not touch SDL window calls.
- iOS: the OS owns the loop and calls back per frame (animation callback or `SDL_AppIterate`), which is compatible with "the Platform Layer owns the loop" only if the layer is the thing receiving that callback.
- Metal view destruction ordering (view before window) and the `NSHighResolutionCapable` app bundle key are packaging/lifecycle facts, not data-in facts.

## 5. .NET 11 on macOS and iOS

### 5.1 NativeAOT status

All Learn pages read 2026-12-14; "updated" dates are those shown on the page.
- Overview (updated 2026-12-03, https://learn.microsoft.com/dotnet/core/deploying/native-aot/): .NET 9+ supports macOS x64/arm64, iOS arm64, iOSSimulator, tvOS and MacCatalyst. macOS prerequisite is the latest Command Line Tools for Xcode. Limitations: no dynamic loading, no `Reflection.Emit`, requires trimming, `System.Linq.Expressions` is interpreted, "Windows: No built-in COM".
- Cross-compile (updated 2025-08-22, .../native-aot/cross-compile): "Native AOT does not support cross-OS compilation"; cross-architecture (x64/arm64) on the same OS only. So an `osx-arm64` or `ios-arm64` binary has to be produced on macOS **[inferred from that statement]**; a Windows or Linux host cannot produce it.
- iOS-like platforms (updated 2026-12-04, .../native-aot/ios-like-platforms/): starting .NET 9; needs `PublishAot` plus `PublishAotUsingRuntimePack` for non-OS-specific projects; RIDs `ios-arm64`, `iossimulator-*`, `maccatalyst-*`, `tvos-*`.
- Custom frameworks page (.../ios-like-platforms/creating-and-consuming-custom-frameworks): no built-in ObjC interop; a dylib must be packaged into a framework (`install_name_tool`, `lipo`, `Info.plist`) and consumed from Xcode with "Embed and Sign"; `UnmanagedCallersOnly` exports; `NativeLib=Static` is possible.
- MAUI NativeAOT (updated 2026-12-02, https://learn.microsoft.com/dotnet/maui/deployment/nativeaot): CoreCLR is the default runtime in .NET 11; Mono is not supported there; diagnostics are partial; heap analysis is unsupported; `dotnet publish` is required (not `build -t:Publish`); trim/AOT warnings mean the app is not compatible.
- .NET 11 runtime what's-new (GA, updated 2026-12-10, https://learn.microsoft.com/dotnet/core/whats-new/dotnet-11/runtime): Apple minimum is M1 for arm64 and x86-64-v2 for x64; NativeAOT interface dispatch is faster; cached interface dispatch on non-JIT platforms such as iOS (up to 200x); file locking disabled by default on iOS/tvOS; in-process crash reports also on macOS; Runtime Async supports NativeAOT.
- .NET 11 overview (updated 2026-12-01, .../whats-new/dotnet-11/overview): `dotnet test` support for iOS/macOS/MacCatalyst projects.

### 5.2 Distribution

- .NET macOS publish page (updated 2026-10-26, https://learn.microsoft.com/dotnet/core/deploying/macos): needs an Apple Developer account, Xcode Command Line Tools and the SDK. The apphost must be signed (Developer ID Application certificate) with a stable code-signing identifier. Non-AOT apps need `com.apple.security.cs.allow-jit`; NativeAOT apps need no entitlements. Optional debug entitlements: `get-task-allow`, `cs.debugger`. No direct universal binaries: publish per RID and merge with `lipo`, then re-sign (the examples use ad-hoc `codesign --sign -`). NativeAOT output is much smaller than single-file.
- Notarisation (https://developer.apple.com/documentation/security/notarizing-macos-software-before-distribution , read 2026-12-14): Developer ID signing, Hardened Runtime, secure timestamp, `notarytool`; stapling; Mac App Store submission does not need separate notarisation. Common failures: https://developer.apple.com/documentation/security/resolving-common-notarization-issues.
- Whether the Apple Developer Programme cost, or a hosted Mac for signing, is required beyond what the page states was not looked up. **[gap]**

## 6. MoltenVK and Vulkan on Metal

- MoltenVK (https://github.com/KhronosGroup/MoltenVK, README and API metadata read 2026-12-14): the README states "Khronos has deprecated MoltenVK"; community best-effort maintenance; targets Vulkan 1.4 but is not fully conformant; Apache-2.0; build needs Xcode 15.0.1+; latest release v1.4.2 (2026-07-24); last push 2026-10-13. Khronos recommends KosmicKrisp for Apple Silicon, and MoltenVK remains the recommendation for Intel Macs and iOS. Some features need `MVK_USE_METAL_PRIVATE_API=1`, which makes the app ineligible for the App Store.
- KosmicKrisp (Mesa docs, https://docs.mesa3d.org/drivers/kosmickrisp.html, read 2026-12-14): Vulkan conformant, built on Metal 4, requires macOS 26+ and Apple Silicon, tested against CTS 1.4.6.2, no iOS yet, experimental feature gating, M1/M2 have more issues.
- The per-feature limitations of MoltenVK (the README refers to a separate user guide) were not read. **[gap]**

## 7. GitHub-hosted macOS runners

Source: https://docs.github.com/en/actions/reference/runners/github-hosted-runners (read 2026-12-14).
- macOS arm64 labels `macos-latest`, `macos-15`, `macos-26`, `xcode-27`: 3 vCPU, 7 GB RAM, 14 GB SSD. Intel labels `macos-15-intel`, `macos-26-intel`: 4 vCPU, 14 GB. Nested virtualisation is not supported on arm64. Public repositories get free standard runners.
- The page does not mention a GPU or Metal for macOS runners.
- Runner image `macos-15-arm64` 20261207.0585.1 (https://github.com/actions/runner-images/blob/main/images/macos/macos-15-arm64-Readme.md): macOS 15.8.3, Xcode up to 26.3, .NET SDKs 8/9/10/11.0.100. No hardware, GPU or Metal section.
- GitHub blog (2023-10-02, https://blog.github.com/news-insights/product-news/introducing-the-new-apple-silicon-powered-m1-macos-larger-runner-for-github-actions/): the M1 larger runner has "GPU hardware acceleration enabled by default". It concerns a larger (paid) runner; Metal is not mentioned.
- Secondary evidence, WebKit bug 278277 (2024-08, https://bugs.webkit.org/show_bug.cgi?id=278277): the macos-13 runner exposed an "Apple Paravirtualized Graphics Device" (Metal 2) that ANGLE rejected as too old; macos-14 M1 virtual runners worked. This is a third-party report, not GitHub documentation. Also https://github.com/actions/runner-images/issues/9254.
- **Conclusion for the CI decision (ADR 0027, not readable here):** there is no first-party statement that standard hosted macOS runners expose a usable `MTLDevice`; a Metal-device unit/render test on them is **[unverified]**. Intel-runner paravirtualised GPU behaviour is also unverified.

## Not verified / gaps

- ADR 0022 (Features and Limits) and ADR 0027 (CI) are not in committed `main`; all comparisons against them are inferred from ADR 0008/0009 and `GLOSSARY.md`.
- `ObjectiveCMarshal` behaviour under NativeAOT (the Learn page lists only platform-support source links).
- SharpMetal NativeAOT compatibility; dotnet/macios Metal binding AOT/trim status.
- Licensing and redistribution of Apple's Windows-hosted Metal tools and of Metal shader converter.
- Metal.NET's licence on NuGet (GitHub says MIT; NuGet expression blank).
- Measured start-up cost (microseconds or milliseconds) of `newLibraryWithSource` versus a prebuilt `.metallib` or binary archive.
- Full reading of the WGSL and WebGPU specs (64-bit atomics, complete default limits table); a feature-by-feature WGSL-to-MSL mapping; accuracy bounds of MSL maths versus WGSL.
- Exact Metal limits per GPU family (the Feature Set Tables limits table is garbled in text extraction; per-family mapping is inferred).
- MoltenVK per-feature limitations.
- Whether standard GitHub-hosted macOS runners (arm64 or Intel) expose a usable Metal GPU.
- Apple Developer Programme requirements and costs beyond what the .NET and Apple pages state.

## Sources

All read 2026-12-14 unless a different date is given.

- https://github.com/apple/metal-cpp
- https://github.com/IsaacMarovitz/SharpMetal ; https://www.nuget.org/packages/SharpMetal
- https://github.com/qian-o/Metal.NET ; https://www.nuget.org/packages/Metal.NET
- https://github.com/dotnet/macios ; https://github.com/dotnet/macios/blob/main/LICENSE
- https://github.com/dotnet/Silk.NET ; https://github.com/TerraFX/terrafx.interop.vulkan
- https://learn.microsoft.com/dotnet/api/metal
- https://learn.microsoft.com/dotnet/api/system.runtime.interopservices.objectivec.objectivecmarshal (updated 2026-09-09)
- https://developer.apple.com/documentation/metal/metal-libraries
- https://developer.apple.com/documentation/metal/building-a-shader-library-by-precompiling-source-files
- https://developer.apple.com/documentation/metal/mtldevice/makelibrary(source:options:)
- https://developer.apple.com/documentation/metal/metal-binary-archives
- https://developer.apple.com/documentation/metal/mtlcompileoptions
- https://developer.apple.com/documentation/metal/mtldevice/maxbufferlength
- https://developer.apple.com/documentation/metal/mtlcomputecommandencoder/setbytes(_:length:index:)
- https://developer.apple.com/documentation/quartzcore/cametallayer
- https://developer.apple.com/metal/tools/
- https://developer.apple.com/metal/shader-converter
- https://developer.apple.com/metal/Metal-Shading-Language-Specification.pdf (4.1, 2026-06-04)
- https://developer.apple.com/metal/Metal-Feature-Set-Tables.pdf (2026-10-23)
- https://github.com/libsdl-org/SDL/blob/release-3.4.22/include/SDL3/SDL_metal.h (and `SDL_video.h`, `SDL_init.h`, `SDL_events.h`, `SDL_system.h`, `docs/README-ios.md`, `docs/README-macos.md`, `docs/README-main-functions.md` in the same tag; release 2026-12-01)
- https://learn.microsoft.com/dotnet/core/deploying/native-aot/ (updated 2026-12-03)
- https://learn.microsoft.com/dotnet/core/deploying/native-aot/cross-compile (updated 2025-08-22)
- https://learn.microsoft.com/dotnet/core/deploying/native-aot/ios-like-platforms/ (updated 2026-12-04)
- https://learn.microsoft.com/dotnet/core/deploying/native-aot/ios-like-platforms/creating-and-consuming-custom-frameworks
- https://learn.microsoft.com/dotnet/maui/deployment/nativeaot (updated 2026-12-02)
- https://learn.microsoft.com/dotnet/core/whats-new/dotnet-11/runtime (updated 2026-12-10)
- https://learn.microsoft.com/dotnet/core/whats-new/dotnet-11/overview (updated 2026-12-01)
- https://learn.microsoft.com/dotnet/core/deploying/macos (updated 2026-10-26)
- https://developer.apple.com/documentation/security/notarizing-macos-software-before-distribution
- https://developer.apple.com/documentation/security/resolving-common-notarization-issues
- https://github.com/KhronosGroup/MoltenVK
- https://docs.mesa3d.org/drivers/kosmickrisp.html
- https://docs.github.com/en/actions/reference/runners/github-hosted-runners
- https://github.com/actions/runner-images/blob/main/images/macos/macos-15-arm64-Readme.md
- https://github.com/actions/runner-images/issues/9254
- https://bugs.webkit.org/show_bug.cgi?id=278277 (2024-08)
- https://blog.github.com/news-insights/product-news/introducing-the-new-apple-silicon-powered-m1-macos-larger-runner-for-github-actions/ (2023-10-02)
- https://www.w3.org/TR/WGSL/ (CRD 2026-11-28) ; https://www.w3.org/TR/webgpu/ (CRD 2026-11-16)
- https://github.com/gpuweb/gpuweb/wiki/Implementation-Status
- Repo, committed `main`: `docs/adr/0008-rhi-shaped-like-webgpu-over-our-own-backends.md`, `docs/adr/0009-shaders-are-wgsl-compiled-by-our-own-managed-compiler.md`, `docs/adr/0016-platform-layer-is-data-in-per-frame-and-recorded-commands-out.md`, `GLOSSARY.md`; branch `research/vulkan-dx12-bindings`: `docs/research/03-vulkan-dx12-bindings.md`.
