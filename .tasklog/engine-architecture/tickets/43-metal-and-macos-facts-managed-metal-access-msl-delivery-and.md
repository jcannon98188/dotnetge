---
kind: ticket
title: "Metal and macOS facts: managed Metal access, MSL delivery and NativeAOT on macOS"
status: resolved
type: research
tags: [macos, metal]
created: 2026-12-15
updated: 2026-12-15T04:39:16Z
---

## Question

Gather primary-source facts the macOS and Metal design decision waits on. Facts only; no decision.

- How managed code can drive Metal today: `objc_msgSend` and the Objective-C runtime, metal-cpp, and the existing .NET bindings (for example TerraFX, Silk.NET, and the .NET for macOS and iOS Metal bindings): licence, maintenance state, function-pointer or NativeAOT-friendliness, and whether any is reflection-free.
- MSL delivery: whether MSL source can be compiled at run time on a device (`newLibraryWithSource`), whether a precompiled `.metallib` needs the Xcode toolchain (and so a Mac) to produce, and what each costs at start-up; the MSL language and feature set against the Features and Limits in ADR 0022 and WGSL.
- Windowing: SDL3's macOS and iOS support for a Metal-backed view (`SDL_Metal_CreateView`, CAMetalLayer), main-thread requirements, and anything the Platform Layer contract (ADR 0016) would need.
- .NET 11 on macOS and iOS: NativeAOT support and status for osx-arm64, osx-x64 and ios-arm64, trimming and interop limits, and what distribution needs (code signing, notarisation).
- MoltenVK and any Vulkan-on-Metal route: current status.
- Whether GitHub-hosted macOS runners are available and what they offer for Metal (a real GPU or none), as a fact for the CI decision (ADR 0027).

Context: nobody on the project has a Mac, so none of this can be verified locally (map Notes). Prior art: the Vulkan and DX12 binding research (docs/research/ on branch research/vulkan-dx12-bindings) already covers Metal at a high level. Capture findings per the research skill on a throwaway `research/metal-and-macos` branch.

## Answer

Findings (as of 2026-12-14) are on branch `research/metal-and-macos`, file `docs/research/43-metal-and-macos.md`, commit 70c9ec5. Facts only; nothing could be verified on a Mac.

**Managed access to Metal**
- Metal.NET (MIT) targets net10.0 only and is `IsAotCompatible`. It casts `objc_msgSend` to a `delegate* unmanaged` per signature. Last published 2026-11-13.
- SharpMetal (MIT, net8/net9) uses `[LibraryImport]` overloads and `Marshal.GetFunctionPointerForDelegate` for blocks. Last commit 2025-11-19. NativeAOT compatibility is unverified.
- `dotnet/macios` (MIT) binds Metal and Metal 4, but only for Apple target frameworks.
- metal-cpp is C++ only (Apache-2.0). No Silk.NET or TerraFX Metal package was found.

**MSL delivery**
- `makeLibrary(source:options:)` compiles MSL source on the device in two stages: source to Metal IR, then to a GPU binary.
- A `.metallib` is built offline. Apple says Windows-hosted Metal tools exist, but their licence terms are not stated.
- No measured start-up cost was found.
- MSL 4.1 is C++17-based with no exceptions, no `new`/`delete` (placement new only from 4.1), no `virtual` and no C++ standard library. Fast-math is the default. SIMD reductions and mesh shading need Apple7 (M1+). 64-bit atomics need Apple9.

**Windowing**
- SDL3's Metal view create/destroy/layer calls and window calls are main-thread only, which fits ADR 0016's single-thread rule. On iOS the OS owns the loop.

**NativeAOT and distribution**
- NativeAOT is documented for macOS x64/arm64 and iOS arm64 since .NET 9. It needs the Xcode Command Line Tools and does not support cross-OS compilation.
- Distribution needs an Apple Developer account, Developer ID signing and notarisation. NativeAOT apps need no JIT entitlement.

**Vulkan on Metal**
- Khronos has deprecated MoltenVK and points to KosmicKrisp (macOS 26+, Apple Silicon only).

**CI**
- GitHub-hosted macOS arm64 and Intel runners exist, free for public repos. No first-party source says they expose a usable Metal GPU, so that is unverified.

**Gap:** ADR 0022 and ADR 0027 are uncommitted in the main working tree, so the researcher could not read them. Comparisons against Features and Limits use ADR 0008/0009 and `GLOSSARY.md` wording and are marked inferred in the file. The design ticket should recheck those comparisons against the real ADR 0022.
