---
kind: ticket
title: Native dependencies and Platform Layer implementation
status: resolved
type: grilling
created: 2026-12-11
updated: 2026-12-11T03:37:59Z
---

## Question

The standing rule limits the native boundary to the OS and driver API surface reached through our own generated bindings; any other native dependency needs a recorded decision. The windowing/input and binding research shows SDL3 covers every V1 and design-for platform (zlib licence, IME, gamepad, Emscripten) while writing our own Win32, X11/Wayland and DOM layers keeps everything managed but costs a lot, including source-generated COM under NativeAOT. Decide how Platform Layers are implemented (SDL3 bound by us vs our own per-OS layers vs a mix, e.g. own on Windows and the browser), whether SDL3 counts as an accepted exception to managed-first, how its binaries are shipped and trimmed, and what the headless Platform Layer needs. Also decide whether bindings come from our own generator or TerraFX/Vortice-style existing packages, referencing the Vulkan/DX12 binding research.

## Comments

From Browser V1 runtime strategy (ADR 0006): the browser Platform Layer is split into a main-thread shim (canvas and DOM-only input and devices) and a worker host, joined by one message protocol with a same-thread fallback placement. SDL3's Emscripten backend renders on the main thread only and a worker port was declined upstream (SDL #11264), so SDL3 is a poor fit for the browser half. All runtime-specific browser code (`[JSImport]`/`[JSExport]`, Emscripten linking) stays inside this layer.

## Answer

Decided (ADR 0007; terms Surface and Input Batch in GLOSSARY.md):

1. **Desktop (Windows, Linux):** the Platform Layer is SDL3 bound by us, used only for windowing, input, IME, gamepad and HiDPI. SDL3 is the single accepted native exception beyond OS and driver APIs. The Platform Layer interface stays narrow enough that managed per-OS layers could replace SDL3 later. No SDL_GPU, SDL_mixer or other SDL subsystems.
2. **Browser:** our own DOM shim plus worker host (ADR 0006); no SDL3 in the browser build.
3. **Bindings:** one in-repo generator (blittable structs, `delegate* unmanaged`, runtime marshalling disabled) for SDL3, Vulkan (vk.xml) and D3D12 (DirectX-Headers). No TerraFX, Vortice or Silk.NET dependencies. DXGI is a small hand-written subset because its header licence is unresolved. Metal bindings (objc_msgSend) are deferred to the macOS work.
4. **Headless:** a first-class Platform Layer with no native dependencies, driven by manual or real-time stepping and scripted input. Whether a headless Game has a null or software graphics Service belongs to the rendering ticket.
5. **Common input:** every Platform Layer produces the same platform-neutral, unmanaged Input Batch, with translation at the edge.
6. **Shipping:** one pinned SDL3 version as a per-RID native-asset package, loaded app-local first, deliberate version bumps; static linking into NativeAOT optional later.
7. **Surface:** the Platform Layer gives the renderer a neutral Surface description (kind, native handles, pixel size, display scale); graphics backends never see SDL3 types.
8. **Frame pump:** desktop runs its own pump with SDL_MAIN_HANDLED. SDL main callbacks are a later mobile concern, and the Game's Frame entry point stays host-agnostic.
