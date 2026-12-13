---
kind: ticket
title: Vulkan and DX12 binding strategies
status: resolved
type: research
created: 2026-12-11
updated: 2026-12-11T02:11:53Z
---

## Question

How do existing .NET projects bind Vulkan and DX12 (Silk.NET, TerraFX.Interop, Vortice, others), and what would owning our own generated bindings cost? Cover generation inputs (vk.xml, Windows metadata / d3d12.h), licences, NativeAOT / trim friendliness, function-pointer vs delegate loading, maintenance burden, and which parts are reusable under the open-source goal. Also note what Metal (macOS) bindings would require, for the design-for-macOS constraint. Primary sources only. Facts only; no recommendation.

## Answer

Facts and constraints only (researched 2026-12-10, primary sources; detail, versions and source URLs in docs/research/03-vulkan-dx12-bindings.md on branch research/vulkan-dx12-bindings).

Existing .NET bindings (all MIT): Silk.NET 2.23.0 (2026-01-22; maintainers say 2.x is ad-hoc, 3.0 unreleased and not on NuGet; Vulkan from vk.xml, D3D12 via ClangSharp; 2.x uses SilkTouch [NativeApi] source generation with a documented history of overload explosion, signature errors and NativeAOT/reflection trouble). TerraFX.Interop.Windows 10.0.28000 (2026-11-16; ClangSharp, blittable, lpVtbl + delegate* unmanaged[MemberFunction], disable-runtime-marshalling, stated trim/AOT goals; ports D3D12 from DirectX-Headers, DXGI from Windows SDK headers) and TerraFX.Interop.Vulkan 1.4.328.1 (2025-10-25, lags header 363; static DllImport via loader plus a DllImportResolver). Vortice.Vulkan 3.4.0 (2026-11-24; CppAst plus vk.xml generator, delegate* unmanaged, own GetInstanceProcAddr/GetDeviceProcAddr dispatch tables, probes MoltenVK names on macOS). Vortice.Windows (SharpGen wrappers; D3D12 3.8.3 2026-03-04; no AOT statement found) and Vortice.Win32 3.2.3 (win32json, struct COM). CsWin32 0.3.371 (documented NativeAOT/disabled-marshalling mode; win32metadata does not relicense SDK headers).

Inputs: vk.xml and Vulkan-Headers (tag 1.4.363.0) are Apache-2.0 OR MIT; about 770 commands, 715 extensions, 1,749 structs (approximate regex counts), tags every few weeks. d3d12.h/idl in microsoft/DirectX-Headers v1.621.0 (2026-12-02) are MIT, with 104 interfaces and 369 D3D12_ structs. DXGI (IDXGIFactory/SwapChain/Adapter) is not in DirectX-Headers; it exists only in Windows SDK headers ("All rights reserved"), win32metadata or win32json derivations, and licence implications are unresolved. DXC is University of Illinois licensed; Agility SDK needs D3D12SDKVersion/D3D12SDKPath exports from the host exe and an app-local D3D12Core.dll.

.NET constraints: NativeAOT on Windows has no built-in COM and no runtime IL stubs; the AOT-friendly COM paths are lpVtbl function-pointer structs, [GeneratedComInterface]/ComWrappers (.NET 8+), or CsWin32 structs. DisableRuntimeMarshalling makes in/ref/out parameters and SetLastError unsupported and requires blittable types. Microsoft guidance: prefer LibraryImport, function pointers and [UnmanagedCallersOnly] over delegates. The C# 15/.NET 11 preview memory-safety model requires extern/LibraryImport to be marked safe or unsafe. Vulkan loader: static linking is no longer supported; apps fetch vkGetInstanceProcAddr dynamically; device-level pointers from vkGetDeviceProcAddr bypass loader trampolines (direct to the driver when no layers are enabled); loader names are vulkan-1.dll, libvulkan.so.1, libvulkan(.1).dylib.

Ownership cost facts: ClangSharp 23.1.5 needs the .NET 11 SDK plus libclang native packages; TerraFX generation is pinned to Windows SDK 10.0.28000 and a local Vulkan SDK; Vortice vendors Vulkan headers and uses CppAst. Existing projects show release lag (TerraFX.Vulkan 365 days behind header ticks; Silk.NET 14 months between releases) and sponsor/volunteer-dependent maintenance. Vortice also ships native builds of VMA, SPIRV-Cross, shaderc, D3D12MA (extra native dependencies).

Metal: Objective-C/Swift API; the only Apple-provided non-ObjC entry is metal-cpp (Apache-2.0, header-only C++17, tracks macOS 27). Managed access means Objective-C runtime objc_msgSend, which must be cast to a matching function-pointer type per signature (stret/fpret variants on x86-64). SharpMetal (MIT, net8/9, last push 2025-11-19) generates C# by parsing metal-cpp headers and uses LibraryImport objc_msgSend overloads; dotnet/macios has Metal bindings only for Apple TFMs. MoltenVK (Apache-2.0) is deprecated (community best-effort); KosmicKrisp (Mesa) is recommended for Apple Silicon on macOS 26+ (Metal 4, no iOS yet). WSI groups for metal/macos/ios exist in vk.xml.

Could not verify: Apple's own docs on Metal having no C API (JS-rendered; inferred from metal-cpp and objc4 headers); NativeAOT status of Vortice.Windows and Vortice.Vulkan (no publish tested); Windows SDK header redistribution licence; Silk.NET 3.0 timeline and code state; the DirectX-Headers tag to Agility SDK version mapping; KosmicKrisp licence; entity counts are regex-approximate.

Detail: branch research/vulkan-dx12-bindings, file docs/research/03-vulkan-dx12-bindings.md (commit b170117; pushed, no PR opened).
