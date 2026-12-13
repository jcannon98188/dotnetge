---
kind: ticket
title: Windowing and input without heavy native dependencies
status: resolved
type: research
created: 2026-12-11
updated: 2026-12-11T02:10:50Z
---

## Question

What are the options for windowing, input and surface creation on Windows, Linux (X11 and Wayland) and the browser, given the managed-first rule? Compare SDL3 and GLFW (thin native libraries bound by us) against writing our own thin platform layers per OS (Win32, X11/Wayland, DOM events), covering licensing, size, AOT friendliness, gamepad/IME/HiDPI support, effort, and how each fits the later macOS/mobile design-for constraint. Primary sources only. Facts only.

## Answer

Facts (compiled 2026-12-10; detail and sources in branch `research/windowing-and-input`, file `docs/research/04-windowing-and-input.md`):

SDL3: zlib; stable 3.4.22 (2026-12-01), roughly monthly patch releases; main is 3.5.0 unreleased. Platforms: Windows, Linux (X11 + Wayland, both dlopen'd by default), macOS, iOS/tvOS, Android, Emscripten browser, consoles only via NDA forks. Native handles exposed as window properties (HWND, wl_surface/wl_display, X11 window, Cocoa, UIKit, Android, Emscripten canvas id) so we can make our own Vulkan/DX12/WebGPU/Metal surfaces. IME composition + candidate events exist; gamepad stack has HIDAPI/XInput/GameInput/RawInput/WGI backends, rumble, sensors, touchpad. HiDPI model documented per platform with pixel-density and display-scale events. SDL_GPU WebGPU backend exists only on main, not in 3.4.22. Windows x64 runtime zip is 1.17 MB. C# bindings exist (flibitijibibo zlib, ppy MIT, edwardgushchin) with no verified NativeAOT claims; MonoGame DesktopGL still on SDL 2.32.10.

GLFW: zlib; 3.5.1 (2026-07-31), previous 3.4 (2024-02). Backends: Win32, Cocoa, X11, Wayland only (runtime platform select, Wayland preferred since 3.4). No browser or mobile backend (header reserves an id for a third-party Emscripten port). No IME preedit/composition API; gamepad is buttons/axes with SDL_GameControllerDB mappings and no documented rumble/gyro.

Own layers: Win32 needs Per-Monitor V2 DPI + WM_DPICHANGED handling, GameInput (Microsoft says use it for all new code; COM-style, NuGet Microsoft.GameInput, Win10 19H1+) and TSF/IMM for IME. NativeAOT has no built-in COM on Windows; source-generated COM (GeneratedComInterface, IUnknown-only) and LibraryImport are the AOT-friendly paths (GameInput fit not verified). Wayland: socket wire protocol is documented and bindings are expected to generate stubs from XML, but needs xdg-shell (stable) plus staging/unstable protocols for IME (text-input-v3 unstable), fractional-scale, pointer lock, cursor shape, decorations. X11 sunset: KDE Plasma 6.8 Wayland-only (KDE blog 2025-11-26); GNOME 50 X11 removal rests on press only. Browser: DOM specs are all W3C Working Drafts (UI Events, Gamepad, Pointer Lock 2.0, EditContext) reached via JSImport/JSExport.

.NET 11 is GA: CoreCLR-on-WASM works, NativeFileReference re-link works for it, NativeAOT publish for WASM mentioned, NativeAOT-LLVM branch still self-described experimental. One user report (emscripten#25404) got SDL3 windows running in .NET wasm-tools on Emscripten 3.1.56; no current-toolchain confirmation.

macOS/mobile: SDL3 covers them; GLFW macOS only; own layers need Objective-C runtime / JNI interop (ObjectiveCMarshal is marshalling support, not a full bridge). Consoles need vendor SDKs in every option.

Not verified: uncompressed/Linux SDL3 binary sizes, PublishAot browser-wasm support status, GLFW native-access names and per-platform gamepad backends, Wayland tiers (taken from wayland.app), GNOME 50 X11 removal (secondary), X11/XInput2/TSF effort, GameInput vs source-generated COM compatibility.
