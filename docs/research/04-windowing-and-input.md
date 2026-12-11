# Windowing and input without heavy native dependencies

Research for ticket `engine-architecture/04`. Compiled 2026-12-10. Facts and constraints only; no design decisions.

**Question.** What are the options for windowing, input and surface creation on Windows, Linux (X11 and Wayland) and the browser, given the managed-first rule? Compare SDL3 and GLFW (thin native libraries we bind) against writing our own thin platform layers per OS (Win32, X11/Wayland, DOM events). Cover licensing, size, AOT friendliness, gamepad/IME/HiDPI support, effort, and fit with the later macOS/mobile design-for constraint.

**Standing constraints (from the map).** Managed-first (native boundary = OS/driver API surface, via our own generated bindings: function pointers + source generators); no reflection, NativeAOT and trim safe; V1 = Windows, Linux, browser WASM; macOS/mobile/console not built in V1 but must not be precluded; any other native dependency needs a recorded decision.

## How to read this

- Every claim carries a source link and the version or date of that source.
- "Verified" means read in a primary source (official docs, spec, source tree or release data). Where a claim rests on a secondary source, or could not be verified, it is flagged in text and collected in [Unverified or weak](#unverified-or-weak-claims).
- Primary-source note: GitHub release/contents API output, header files and docs from the project's own repository count as primary for that project.

## Summary of key facts

1. **SDL3** (zlib license) is at stable **3.4.22 (2026-12-01)**, with 3.4.0 on 2026-01-01 and a roughly monthly patch cadence ([release data](https://github.com/libsdl-org/SDL/releases)). `main` is already 3.5.0 (unreleased). It supports Windows, Linux (X11, Wayland, KMS/DRM), macOS, iOS, Android, **Emscripten (browser)**, and consoles via NDA forks ([README-platforms](https://github.com/libsdl-org/SDL/blob/release-3.4.22/docs/README-platforms.md)).
2. **GLFW** (zlib license) is at **3.5.1 (2026-07-31)**; 3.4 was 2024-02-23 ([release data](https://github.com/glfw/glfw/releases), [changelog](https://www.glfw.org/changelog.html)). It supports Windows, macOS, X11, Wayland only. Its docs and `glfw3.h` list no iOS/Android/browser backend. The header reserves a platform id for an *external* Emscripten port ([glfw3.h 3.5.1](https://github.com/glfw/glfw/blob/3.5.1/include/GLFW/glfw3.h)).
3. **IME.** SDL3 exposes composition and candidate-list events (`SDL_EVENT_TEXT_EDITING`, `SDL_EVENT_TEXT_EDITING_CANDIDATES`). GLFW 3.5.1 has no preedit/composition API. Its docs describe text input only as Unicode code points, with dead-key composition ([input guide](https://www.glfw.org/docs/latest/input_guide.html), [glfw3.h](https://github.com/glfw/glfw/blob/3.5.1/include/GLFW/glfw3.h)).
4. **Gamepad.** SDL3 has its own joystick/gamepad stack: HIDAPI drivers per vendor, plus XInput/GameInput/RawInput/WGI hints on Windows and evdev on Linux. It has rumble, trigger rumble, touchpad and sensors. GLFW has button/axis state only, with mappings from SDL_GameControllerDB and no documented rumble, haptics or gyro.
5. **Native AOT and managed bindings.** Native AOT forbids dynamic loading and runtime codegen and has "no built-in COM" on Windows ([Native AOT overview](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/), updated 2026-12-03). `LibraryImport` and `GeneratedComInterface` are the documented AOT-friendly interop paths ([P/Invoke source generation](https://learn.microsoft.com/en-us/dotnet/standard/native-interop/pinvoke-source-generation), [COM source generation](https://learn.microsoft.com/en-us/dotnet/standard/native-interop/comwrappers-source-generation)). Both SDL3 and GLFW are flat C APIs, so they fit function-pointer bindings.
6. **Browser.** .NET 11 is GA (docs updated 2026-12-10). It supports `NativeFileReference` re-linking for CoreCLR WASM apps and has NativeAOT publish for WASM ([.NET 11 runtime what's new](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime)). The browser "windowing and input" surface is DOM events plus the Gamepad API through JS interop, or SDL3 compiled with Emscripten and linked into the runtime. A real-world SDL3-on-.NET-WASM attempt got `SDL_CreateWindow` working on Emscripten 3.1.56 ([emscripten #25404](https://github.com/emscripten-core/emscripten/issues/25404), closed 2025-09-29).
7. **Own platform layers.** Per-OS requirements are documented in primary sources: Win32 per-monitor DPI v2, Wayland protocol set with mixed stability tiers, DOM W3C specs (mostly Working Drafts). The Wayland wire protocol is a Unix-socket format that can be spoken without libwayland (the spec says language bindings should generate their own stubs from the XML), but this is not a documented-supported path for libwayland-free clients.
8. **X11 sunset.** KDE says Plasma 6.8 is Wayland-only with X11 apps via Xwayland ([KDE blog, 2025-11-26](https://blogs.kde.org/2025/11/26/going-all-in-on-a-wayland-future/)). GNOME's FAQ said the X11 session would be disabled in 49 ([GNOME FAQ, 2025-06-23](https://blogs.gnome.org/alatiera/?p=5198)). Press reports say GNOME 50 (March 2026) removed it. That press claim is **not** confirmed by the GNOME 50 release notes ([release.gnome.org/50](https://release.gnome.org/50/)).

---

## 1. SDL3

### Version, license, activity

- Stable: **3.4.22, released 2026-12-01**. Recent stable cadence: 3.4.0 (2026-01-01), 3.4.2 (02-21), 3.4.4 (04-04), 3.4.6/3.4.8 (05-01, 05-02), 3.4.10 (05-31), 3.4.12 (07-01), 3.4.14 (08-03), 3.4.16 (09-02), 3.4.18 (10-02), 3.4.20 (11-03), 3.4.22 (12-01) ([GitHub release data](https://github.com/libsdl-org/SDL/releases), read via API 2026-12-10). `SDL_version.h` at the 3.4.22 tag confirms 3.4.22.
- `main` declares **3.5.0** in `SDL_version.h` (unreleased dev line; read 2026-12-10).
- License: zlib. `LICENSE.txt` at 3.4.22: "Copyright (C) 1997-2026 Sam Lantinga ... provided 'as-is', without any express or implied warranty" ([LICENSE.txt](https://github.com/libsdl-org/SDL/blob/release-3.4.22/LICENSE.txt)).

### Platforms (V1 and design-for)

From [README-platforms.md](https://github.com/libsdl-org/SDL/blob/release-3.4.22/docs/README-platforms.md) (3.4.22):

- Desktop: Linux, macOS (10.14+), Windows (XP+), BSDs and others.
- Mobile: Android, iOS, HarmonyOS/OpenHarmony. tvOS and visionOS are documented with iOS.
- Web: Emscripten.
- Consoles: Nintendo Switch/Switch 2, PS4, PS5 via separate NDA-only forks; Xbox and Windows GDK listed.
- Not supported: Stadia, NaCl, OS/2, WinPhone, WinRT/UWP, Pandora.
- "The maintainers don't test every listed platform."

### Window, native handles, surfaces

- Window creation flags include `SDL_WINDOW_VULKAN`, `SDL_WINDOW_METAL`, `SDL_WINDOW_HIGH_PIXEL_DENSITY` ([SDL_video.h 3.4.22](https://github.com/libsdl-org/SDL/blob/release-3.4.22/include/SDL3/SDL_video.h)).
- Native handles are exposed as window properties in `SDL_video.h` (3.4.22): `SDL_PROP_WINDOW_WIN32_HWND_POINTER`, `..._WIN32_HDC_POINTER`, `..._WIN32_INSTANCE_POINTER`; `..._WAYLAND_DISPLAY_POINTER`, `..._WAYLAND_SURFACE_POINTER` (plus xdg surface/toplevel/popup pointers); `..._X11_DISPLAY_POINTER`, `..._X11_WINDOW_NUMBER`; `..._COCOA_WINDOW_POINTER`; `..._UIKIT_WINDOW_POINTER`; `..._ANDROID_WINDOW_POINTER`, `..._ANDROID_SURFACE_POINTER`; `..._EMSCRIPTEN_CANVAS_ID_STRING`.
- So an engine that creates its own Vulkan/DX12/WebGPU/Metal surface from raw handles is supported. SDL also provides Vulkan helpers: `SDL_Vulkan_GetInstanceExtensions` and `SDL_Vulkan_CreateSurface` ([SDL_vulkan.h](https://github.com/libsdl-org/SDL/blob/release-3.4.22/include/SDL3/SDL_vulkan.h)).
- SDL_GPU is SDL's own graphics API. In the 3.4.22 source tree `src/gpu` has only `d3d12`, `metal`, `vulkan`. The `main` branch additionally has `webgpu` and `xr` directories (commits dated 2026-12-08, 2026-12-10). This is relevant only if SDL_GPU is considered; it is not required for window/input.

### HiDPI

From [README-highdpi.md](https://github.com/libsdl-org/SDL/blob/release-3.4.22/docs/README-highdpi.md): SDL3 separates window size from pixel size. It provides `SDL_GetWindowPixelDensity`, `SDL_GetWindowDisplayScale`, `SDL_GetWindowSizeInPixels`, and the events `SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED` and `SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED`. It documents the platform model difference: Windows/Android use physical pixels plus a content scale; macOS/iOS use logical coordinates plus a density flag; "On Linux, X11 uses a similar approach to Windows and Wayland uses a similar approach to macOS."

### Wayland and X11

- Wayland is "favored over X11 by default in SDL3" ([README-wayland.md](https://github.com/libsdl-org/SDL/blob/release-3.4.22/docs/README-wayland.md)). Documented limitations: toplevel windows cannot position themselves; no global cursor position outside windows; minimize state not reported when done via window controls; window icons need `xdg-toplevel-icon-v1`; decorations need libdecor (e.g. on GNOME) or are missing; windows appear only after a first buffer is presented.
- SDL ships vendored Wayland protocol XMLs including `text-input-unstable-v3`, `fractional-scale-v1`, `viewporter`, `cursor-shape-v1`, `pointer-constraints`, `relative-pointer`, `xdg-activation-v1`, `xdg-toplevel-icon-v1`, `pointer-warp-v1`, `color-management-v1` ([wayland-protocols dir at 3.4.22](https://github.com/libsdl-org/SDL/tree/release-3.4.22/wayland-protocols)).
- X11, Wayland, libdecor and KMS/DRM support are loaded dynamically by default (`SDL_X11_SHARED`, `SDL_WAYLAND_SHARED`, `SDL_WAYLAND_LIBDECOR_SHARED`, `SDL_KMSDRM_SHARED` default ON when `SDL_DEPS_SHARED`) ([CMakeLists.txt 3.4.22](https://github.com/libsdl-org/SDL/blob/release-3.4.22/CMakeLists.txt)). So one `libSDL3.so` need not hard-link libX11/libwayland.

### Input: keyboard, IME, gamepad

- IME/text: `SDL_EVENT_TEXT_EDITING` ("Keyboard text editing (composition)") and `SDL_EVENT_TEXT_EDITING_CANDIDATES`; text input is off by default and enabled via `SDL_StartTextInput`; text-input properties include type, capitalization, autocorrect, multiline ([SDL_events.h](https://github.com/libsdl-org/SDL/blob/release-3.4.22/include/SDL3/SDL_events.h), [SDL_keyboard.h](https://github.com/libsdl-org/SDL/blob/release-3.4.22/include/SDL3/SDL_keyboard.h)). Recent patch notes show ongoing IME fixes (3.4.22 Windows IME window for small text boxes; 3.4.18/3.4.14 X11 IME service crash fixes).
- Gamepad: `SDL_gamepad.h` provides typed gamepads (Xbox 360/One, PS3/4/5, Switch Pro and Joy-Con, GameCube, Steam), touchpads, gyro/accelerometer, rumble and trigger rumble; the hints header shows Windows backends selectable via hints (`SDL_JOYSTICK_RAWINPUT`, `SDL_JOYSTICK_WGI`, `SDL_JOYSTICK_GAMEINPUT`, `SDL_JOYSTICK_DIRECTINPUT`, HIDAPI per vendor) and Linux (`SDL_JOYSTICK_LINUX_CLASSIC` etc.). Release notes show continuous controller additions (3.4.22: 8BitDo, Flydigi; 3.4.12: Emscripten gamepad improvements).
- SDL's joystick source tree has per-platform dirs: `windows`, `linux`, `emscripten`, `apple`, `android`, `hidapi`, `gdk` ([src/joystick](https://github.com/libsdl-org/SDL/tree/release-3.4.22/src/joystick)).

### Browser (Emscripten)

From [README-emscripten.md](https://github.com/libsdl-org/SDL/blob/release-3.4.22/docs/README-emscripten.md) (self-dated October 2024; "things move quickly and we don't update this document often"):

- SDL runs as C compiled with `emcc`; the main loop must be converted to a callback (or use SDL main callbacks); rendering must be on the main thread; vsync via `requestAnimationFrame`.
- Rendering through SDL maps to WebGL/GLES; SDL_GPU WebGPU is only in `main` (see above).
- Threads need COOP/COEP headers and a threaded vs non-threaded build decision.
- Window properties expose canvas id and keyboard element.

**SDL3 and .NET WASM precedent.** [emscripten#25404](https://github.com/emscripten-core/emscripten/issues/25404) (closed 2025-09-29): a user ported a .NET 9 wasm-tools SDL2 project to SDL3 on Emscripten 3.1.56 (the Emscripten version .NET 9 wasm-tools was pinned to) and, after fixing a C# binding bug (`SDL_WindowFlags` must be 64-bit), window creation worked. This shows a path exists; it is one user report, not an official support statement. The .NET docs say prebuilt native deps "typically must be built using the same version of Emscripten used to build the .NET WebAssembly runtime" ([Blazor native dependencies](https://learn.microsoft.com/en-us/aspnet/core/blazor/webassembly-native-dependencies), updated 2026-12-02).

### Size

- Windows runtime zip for 3.4.22: `SDL3-3.4.22-win32-x64.zip` is 1,168,379 bytes (compressed archive; includes readme/licence files alongside the DLL) ([release assets](https://github.com/libsdl-org/SDL/releases/tag/release-3.4.22)). Other assets: win32-arm64 1.12 MB, win32-x86 1.00 MB, source tarball 15.7 MB.
- Uncompressed DLL size and Linux `.so` size were not measured (see unverified list).

### C# bindings and AOT

- **flibitijibibo/SDL3-CS**: zlib license, bindings auto-generated from c2ffi JSON; `SDL3.Core.cs` ".NET 8+"; last commits 2026-01-01 ("Update to SDL 3.4"), 2026-01-11, 2026-07-07 (a no-LLM policy). No NativeAOT statement in README. ([repo](https://github.com/flibitijibibo/SDL3-CS), commit dates via API 2026-12-10).
- **ppy/SDL3-CS** (osu! team): MIT, NuGet `ppy.SDL3-CS` 2026.1002.1 (2026-10-02); platform table: win-x64/x86/arm64, osx, linux-x64/x86/arm64/arm, iOS, Android; no AOT or browser statement ([NuGet](https://www.nuget.org/packages/ppy.SDL3-CS)).
- **edwardgushchin/SDL3-CS** (NuGet `SDL3-CS` 3.4.20, 2026-11-06): native packages for Windows, Linux, macOS, Android, iOS, tvOS; no browser native package; no AOT claim for itself ([NuGet](https://www.nuget.org/packages/SDL3-CS)).
- **Silk.NET 2.23.0 (2026-01-22)** lists GLFW and SDL; 2.x investment is "currently limited", 3.0 in development; MIT ([repo](https://github.com/dotnet/Silk.NET)). No SDL3 or NativeAOT statement found on the README.
- **MonoGame** DesktopGL uses **SDL 2.32.10** per the 3.8.5 release notes; latest 3.8.6.1 (2026-11-04), preview 3.8.7-preview.1 (2026-12-05); release notes mention "Fix AOT type signatures" but not SDL3 ([releases](https://github.com/MonoGame/MonoGame/releases)).
- Any binding set can be replaced by our own generated bindings: SDL3 is a flat C API with a small number of by-value structs and unions (events). No fact in the sources contradicts this; whether our generator handles SDL's header idioms (the SDL3-CS README says the headers "do not provide enough information to generate complete C# bindings") is an effort question, not a verified capability.

### SDL3 summary of constraints

- Needs one native binary per target, built by SDL's CMake (Windows DLL, Linux `.so`, Emscripten static `.a`, later Apple frameworks, Android `.so`).
- Single API surface covering all V1 platforms and all design-for platforms except consoles (NDA forks).
- Callbacks: events are polled or via main callbacks; `SDL_AddEventWatch` and others use C function pointers, which map to `[UnmanagedCallersOnly]`.

---

## 2. GLFW

### Version, license, platforms

- Latest: **3.5.1, 2026-07-31**; 3.5 was skipped "because of an accidentally published incorrect Git tag". Previous minor 3.4 on 2024-02-23 ([release data](https://github.com/glfw/glfw/releases), [3.5.1 notes](https://github.com/glfw/glfw/releases/tag/3.5.1)). Changelog: 3.5 release dated 2026-07-30 ([changelog](https://www.glfw.org/changelog.html)).
- License: zlib (`LICENSE.md` at 3.5.1: "Copyright (c) 2002-2006 Marcus Geelnard / 2006-2019 Camilla Lowy").
- Source tree (3.5.1) has backends: `win32_*`, `cocoa_*`, `x11_*`, `wl_*`, `null_*` only. No iOS, Android or browser backend in the repo. `glfw3.h` has a "Reserved platform define for external Emscripten ports: 0x00060006" pointing to a third-party port ([glfw3.h](https://github.com/glfw/glfw/blob/3.5.1/include/GLFW/glfw3.h)).
- 3.5 removed support for Windows XP/Vista and OS X 10.10 and earlier; raised min CMake to 3.16; added `GLFW_UNLIMITED_MOUSE_BUTTONS`; added `glfwGetEGLConfig`/`glfwGetGLXFBConfig`; null platform gained Vulkan headless surface ([changelog](https://www.glfw.org/changelog.html), [news](https://www.glfw.org/docs/latest/news.html)).
- 3.4 added runtime platform selection (`GLFW_PLATFORM`), made Wayland preferred when both are available, fractional scaling on Wayland, `GLFW_SCALE_FRAMEBUFFER`, dynamic loading of all Wayland libraries.

### Window, surfaces, HiDPI

- Vulkan: GLFW provides `glfwGetRequiredInstanceExtensions` and `glfwCreateWindowSurface`; documented WSI extensions: `VK_KHR_win32_surface`, `VK_KHR_xlib_surface`/`VK_KHR_xcb_surface`, `VK_KHR_wayland_surface`, and on macOS `VK_EXT_metal_surface` or `VK_MVK_macos_surface` ([compat guide](https://www.glfw.org/docs/latest/compat.html)).
- GLFW is geared to creating OpenGL/GLES contexts and Vulkan surfaces; for DX12/WebGPU/Metal an app needs native handles via the native-access API. Native-access functions exist (e.g. `glfwGetWin32Window`, `glfwGetWaylandWindow`) in the header; this was not individually verified.
- Content scale: `GLFW_SCALE_TO_MONITOR` and `GLFW_SCALE_FRAMEBUFFER` hints exist in `glfw3.h` 3.5.1.
- Wayland caveats from the compat guide: needs xdg-shell; decorations via libdecor or xdg-decoration, else limited or none; cursor disable needs relative-pointer and pointer-constraints; framebuffer scaling is integer-only without fractional-scale support.
- Min requirements noted: xkbcommon 0.5.0; wayland-protocols 1.15 (xdg-decoration mandatory at build); GLX 1.3; XRandR 1.3.

### Input

- IME: `glfw3.h` 3.5.1 contains **no preedit/composition API** (searched for "preedit", "IME", "input method"; none). The input guide states text input is "a stream of Unicode code points" and supports "composing characters using dead keys" ([input guide](https://www.glfw.org/docs/latest/input_guide.html)). Changelog 3.4 only fixes X11 input-method lifecycle crashes.
- Gamepad: mappings from SDL_GameControllerDB; button and axis arrays only; guide does not mention rumble, haptics or gyro; notes GLFW "does not yet support the output range and modifiers" recently added to SDL mappings.

### Bindings and AOT

- GLFW is a flat C API. Callbacks are C function pointers.
- Silk.NET 2.x provides GLFW bindings (status above). No NativeAOT statement was found for GLFW bindings.

### GLFW summary of constraints

- Windows, Linux (X11 and Wayland in one binary with runtime selection since 3.4), and macOS covered by first-party backends.
- Browser: no first-party backend; mobile: none.
- Input is narrower than SDL3 (no IME composition, no rumble/haptics/gyro documented).

---

## 3. Writing our own thin platform layers

### Windows (Win32)

- Window creation, message pump, raw input and DPI are plain Win32 C APIs reachable with `LibraryImport`. Per-Monitor V2 DPI awareness (Windows 10 1703+) delivers `WM_DPICHANGED` with a suggested rectangle that "it is critical" to use; PMv1 is "very limited"; awareness cannot be changed after process start except via manifest/early API calls ([High DPI guide](https://learn.microsoft.com/en-us/windows/win32/hidpi/high-dpi-desktop-application-development-on-windows), updated 2026-09-10).
- Gamepad: Microsoft says GameInput should be used "for all new code, regardless of the target platform"; available on PC via the `Microsoft.GameInput` NuGet package, supports Windows 10 19H1 (May 2019) and later, and is a "functional superset" of XInput, DirectInput, Raw Input, HID and WinRT input; haptics, sensors and force feedback supported ([GameInput intro](https://learn.microsoft.com/en-us/gaming/gdk/_content/gc/input/overviews/input-overview), page archived, updated 2026-12-02). GameInput is a COM-style API; Native AOT has "no built-in COM" on Windows, but source-generated COM (`GeneratedComInterface`, .NET 8+) is AOT/trim friendly and supports `IUnknown`-derived interfaces only ([COM source generation](https://learn.microsoft.com/en-us/dotnet/standard/native-interop/comwrappers-source-generation)). Whether GameInput's C++-style headers map cleanly to that generator was not verified.
- IME: Text Services Framework is the Windows text-input system, "designed for use by COM programmers using C/C++" ([TSF overview](https://learn.microsoft.com/en-us/windows/win32/tsf/text-services-framework), updated 2025-04-15). Implementing a TSF text store or IMM32 handling for custom-rendered text is the Win32 route to composition events; effort and AOT behaviour not verified. (SDL's 3.4.22 note "IME window not showing for small text boxes on Windows" shows this area has non-trivial edge cases.)
- Surfaces: `HWND` goes directly to `VK_KHR_win32_surface` and DXGI swap chains.

### Linux: Wayland

- Protocol: Unix-domain stream socket (`wayland-0`, overridable via `WAYLAND_DISPLAY`; `WAYLAND_SOCKET` for inherited fd), 32-bit-word messages with an 8-byte header (object id; size+opcode), file descriptors passed as ancillary data. The doc says generated entry points "are not part of the library ABI" and "language bindings should generate their own stubs from the XML" ([Wayland protocol book](http://wayland.freedesktop.org/docs/book/Protocol.html)). The doc does **not** state that a libwayland-free client is supported or recommended.
- A window needs at minimum `xdg-shell` (stable). Features GLFW and SDL rely on, with stability tier as listed by the wayland.app protocol viewer (third-party renderer of the upstream XML; tiers not cross-checked against the wayland-protocols repo, whose site blocked automated fetch): `viewporter` stable; `fractional-scale-v1`, `cursor-shape-v1`, `xdg-activation-v1`, `xdg-toplevel-icon-v1`, `pointer-warp-v1`, `color-management-v1` staging; `text-input-unstable-v3`, `pointer-constraints`, `relative-pointer`, `xdg-decoration`, `idle-inhibit`, `keyboard-shortcuts-inhibit` listed unstable ([wayland.app/protocols](https://wayland.app/protocols/)).
- IME on Wayland uses `zwp_text_input_v3`: `preedit_string`, `commit_string`, `set_cursor_rectangle`, double-buffered until `done(serial)`; the file is in the unstable directory with a warning that backward-incompatible changes may occur ([text-input-v3 page](https://wayland.app/protocols/text-input-unstable-v3)).
- Per the SDL and GLFW docs above, a Wayland client also needs: decoration handling (libdecor or `xdg-decoration`; otherwise client-side drawing), keymap handling (xkbcommon, which GLFW requires at 0.5.0+), pointer-lock protocols for mouse capture, and cannot position toplevel windows.
- Surface: `VK_KHR_wayland_surface` takes a `wl_surface` (and `wl_display` for the presentation-support query) ([Vulkan refpage](https://docs.vulkan.org/refpages/latest/refpages/source/VK_KHR_wayland_surface.html)).

### Linux: X11

- GLFW 3.5.1 needs XRandR 1.3 and GLX 1.3 and uses X input-method (XIM) APIs (changelog fixes). SDL exposes `X11_DISPLAY_POINTER` and `X11_WINDOW_NUMBER` for Vulkan `xlib`/`xcb` surfaces.
- Sunset status: KDE's blog (2025-11-26) says Plasma 6.8 "will be Wayland-exclusive" and X11 apps move to Xwayland; the Plasma X11 session is supported "until early 2027". GNOME's FAQ (2025-06-23) said the X11 session was being disabled "for 49"; press coverage (ghacks 2026-03-20, The Register 2026-03-19, found via search, **not** read in full) states GNOME 50 removed it. The GNOME 50 release notes page does not mention the X11 session. Treat the GNOME 50 detail as secondary.
- Not verified from primary sources in this pass: XInput2 raw motion requirement for mouse look; XKB/XIM specifics; Xlib vs XCB trade-offs.

### Browser (DOM)

- Input specs, all W3C Working Drafts as of the dates read:
  - **UI Events** (Working Draft, 2026-02-21): `KeyboardEvent.key` vs `code` (physical key, layout independent), `compositionstart/update/end`, `isComposing`; "Not all IME systems or devices expose the necessary data to the DOM" ([uievents](https://www.w3.org/TR/uievents/)).
  - **Gamepad** (Working Draft, 2026-11-19): `navigator.getGamepads()` polling, `gamepadconnected`, "standard" mapping (17 buttons, 4 axes), `vibrationActuator` with `dual-rumble` and `trigger-rumble`; returns an empty list until a "gamepad user gesture" is seen ([gamepad](https://www.w3.org/TR/gamepad/)).
  - **Pointer Lock 2.0** (Working Draft, 2026-02-25): `requestPointerLock({unadjustedMovement})` needs transient activation, may fail with `NotAllowedError`, a default unlock gesture must always exist ([pointerlock-2](https://www.w3.org/TR/pointerlock-2/)).
  - **EditContext** (Working Draft, 2026-09-10): API for canvas-style apps to take part in IME text input without offscreen editable elements; `textupdate`, `updateControlBounds`, `updateSelectionBounds`; the page excerpt gave no browser support data ([edit-context](https://www.w3.org/TR/edit-context/)).
  - **WebGPU** (Candidate Recommendation Draft, 2026-11-16): the canvas/surface side is the JS `GPUCanvasContext`; detail on how a context is obtained was not read ([webgpu](https://www.w3.org/TR/webgpu/)).
- Audio-context and similar autoplay-style gates (user activation) are documented in SDL's Emscripten README for audio; the Pointer Lock spec says fullscreen consumes transient activation, so pointer lock must be requested first in the same activation.
- Reaching the DOM from managed .NET WASM code uses `[JSImport]`/`[JSExport]` in `System.Runtime.InteropServices.JavaScript` ([doc](https://learn.microsoft.com/en-us/aspnet/core/client-side/dotnet-interop/), updated 2026-12-02). .NET 11 notes improved `float[]`/`Span<float>` marshalling across the JS boundary ([runtime what's new](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime)).
- Event delivery from JS is callback-driven; SDL3's Emscripten backend translates the same DOM events into SDL events inside the wasm module.

### .NET WASM runtime state (affects any browser option)

From [What's new in .NET 11 runtime](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime) (page updated 2026-12-10, "last updated for the general availability (GA) release"):

- WebCIL loading, better WASM debug symbols, direct `float[]`/`Span<float>` marshalling.
- CoreCLR-on-WebAssembly: WebCIL V1 default; "Native re-link works for CoreCLR WASM apps ... including custom native code via `NativeFileReference` now works"; JS minification in Release; "NativeAOT publish for WASM no longer drops package satellites"; CoreCLR on WASM "now runs the libraries test suite end to end."
- The CoreCLR-on-WASM epic ([dotnet/runtime#121511](https://github.com/dotnet/runtime/issues/121511)) was closed as completed 2026-08-11 ("mostly done"), with the interpreter first, then R2R/RyuJIT work; "native relinking for runtime tests" is still an open gap issue. Whether `PublishAot` for browser-wasm is a supported (non-experimental) target for apps was not established; the NativeAOT-LLVM branch README (`dotnet/runtimelab`) still calls itself "an experimental fork" ([README](https://github.com/dotnet/runtimelab/tree/feature/NativeAOT-LLVM)).
- Native dependencies are statically linked via `NativeFileReference` (`.o`, `.a`, `.bc`, `.wasm`), using Emscripten, and callbacks into managed code use `[UnmanagedCallersOnly]` with function pointers typed as `IntPtr` in `[DllImport]` signatures ([Blazor native dependencies](https://learn.microsoft.com/en-us/aspnet/core/blazor/webassembly-native-dependencies), updated 2026-12-02; the page says it applies to Blazor WebAssembly, so applicability to a non-Blazor engine host is by analogy).

### Cost drivers for "own layers" (facts only, not a recommendation)

- Surface area per platform from the above: Win32 (window, message loop, Raw Input, DPI v2, GameInput COM, TSF/IMM); Wayland (socket protocol, xdg-shell, decorations, xkbcommon, text-input-v3, fractional-scale, viewporter, relative-pointer/pointer-constraints, cursor-shape); X11 (if kept: XRandR, XInput2, XIM, GLX or Vulkan xlib/xcb); DOM (UI Events, Pointer Events, Gamepad, Pointer Lock, EditContext or hidden element for IME, devicePixelRatio, Fullscreen).
- Existing reference sizes (source bytes, GLFW 3.5.1 `src/` files): `win32_window.c` 80,922; `x11_window.c` 107,115; `wl_window.c` 112,835; `win32_init.c` 27,810; `x11_init.c` 69,901; `wl_init.c` 46,900; joystick backends `win32_joystick.c` 26,711. These bound the approximate scale of GLFW's per-platform window/init code but exclude GLFW's shared code and Wayland protocol glue generated at build time ([tree listing via API](https://github.com/glfw/glfw/tree/3.5.1/src)).
- Native AOT forbids runtime codegen and dynamic assembly loading, so all native entry points must be `LibraryImport`/function pointers or source-generated COM; this applies equally to our own layers and to bindings over SDL3/GLFW.

---

## 4. Design-for constraint: macOS, mobile, console

- **SDL3** natively covers macOS, iOS, tvOS, visionOS, Android; Switch, PS4, PS5 via NDA forks; Xbox/GDK listed. Native handles for Cocoa (`COCOA_WINDOW_POINTER`), UIKit, Android (`ANDROID_WINDOW_POINTER`, `ANDROID_SURFACE_POINTER`) exist, and `SDL_WINDOW_METAL` is a creation flag.
- **GLFW**: macOS first-party (Cocoa, with OpenGL deprecated on macOS per the compat guide); no iOS/Android backend.
- **Own layers on Apple/mobile**: .NET exposes `System.Runtime.InteropServices.ObjectiveC` with `ObjectiveCMarshal` (msgSend override options, unhandled-exception propagation handler, tracked-type attribute), which supports interop with the Objective-C runtime but is described as marshalling support rather than a complete bridge ([namespace doc](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.objectivec), updated 2026-05-27). iOS/tvOS/MacCatalyst/Android are Native AOT targets in .NET 9+, with Android "Experimental, no built-in Java interop" ([Native AOT overview](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)). Writing UIKit/Android layers means creating views via the Objective-C runtime or Java/JNI from managed code; no effort estimate was sourced.
- **Vulkan on Apple**: GLFW's compat guide lists `VK_EXT_metal_surface`/`VK_MVK_macos_surface` as the WSI extensions on macOS; the Vulkan driver is third-party (not sourced further here).
- **Consoles** need vendor SDKs in every option; SDL3's console support is via NDA-only forks, not usable without vendor agreements.
- .NET 11 raised minimum CPU baselines (x86-64-v2, Windows Arm64 requires LSE) and made R2R targets newer; this affects all options equally ([runtime what's new](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime)).

---

## 5. Comparison matrix (facts only)

| Axis | SDL3 (3.4.22) | GLFW (3.5.1) | Own layers |
|---|---|---|---|
| License | zlib | zlib | Ours |
| Windows / Linux X11 / Linux Wayland | Yes / Yes / Yes (Wayland default) | Yes / Yes / Yes (Wayland preferred since 3.4) | Win32 / Xlib or XCB / Wayland wire protocol + protocol XMLs |
| Browser | Emscripten backend (first-party); .NET WASM link path shown in one user report | No first-party backend; external third-party port referenced in header | DOM via `JSImport` |
| macOS / iOS / Android | Yes / Yes / Yes | macOS only | Objective-C runtime / JNI interop from managed |
| Console | NDA forks | No | Vendor SDK |
| IME composition | Events for composition and candidates | No preedit API | TSF/IMM, text-input-v3, XIM, DOM composition or EditContext |
| Gamepad | Full stack incl. rumble, sensors, touchpad | Buttons/axes, SDL mapping DB, no documented rumble/gyro | GameInput (COM) / evdev+HID / Gamepad API |
| HiDPI | Documented model per platform, events | Content scale + framebuffer scale hints | Per-OS APIs; Win32 PMv2 + `WM_DPICHANGED` |
| Native binary footprint | One lib (Windows x64 runtime zip 1.17 MB); X11/Wayland/libdecor loaded dynamically by default | Size not measured; Wayland libraries dynamically loaded since 3.4 | None beyond OS libs (libwayland optional in theory, X libs, Vulkan loader) |
| Native dependency per map rule | New native dependency; needs a recorded decision | Same | None new |
| AOT fit | Flat C API; several unofficial C# binding sets, none with a verified NativeAOT statement for the binding itself | Flat C API; Silk.NET lists GLFW | Fully managed, but needs `LibraryImport`/function pointers/source-generated COM |
| Cadence | Monthly patch releases | Minor releases every ~2 years (3.4 2024-02, 3.5.1 2026-07) | n/a |

---

## Unverified or weak claims

- SDL3 library sizes: only compressed Windows zip sizes were read; uncompressed `SDL3.dll` and Linux `libSDL3.so` sizes not measured.
- SDL3 + .NET WASM: only one issue report (emscripten#25404, Emscripten 3.1.56, .NET 9). Current-toolchain (.NET 11 / current Emscripten) compatibility was **not** tested or sourced. A search surfaced a third-party fork ("XdlSharp") claiming browser-wasm linking; it was not evaluated.
- Whether `PublishAot` targeting browser-wasm is a supported non-experimental path in .NET 11: the .NET 11 notes mention "NativeAOT publish for WASM" fixes, but no support-status statement was found; NativeAOT-LLVM branch still self-describes as experimental (page undated).
- GLFW native-access function names for each platform (e.g. HWND/wl_surface getters) were not individually verified.
- GLFW gamepad backend per platform (XInput etc.) and any rumble were not found in the docs; "no documented rumble" is an absence in the input guide, not a source-confirmed negative.
- Wayland protocol stability tiers come from wayland.app (third-party viewer); the upstream wayland-protocols repo (gitlab.freedesktop.org) blocked automated fetch.
- GNOME 50 removing the X11 session rests on press articles (ghacks, The Register, found via search, not read in full); the GNOME 50 release notes do not mention it. GNOME FAQ states the plan for 49 (2025-06) and one headline suggests a reversal for 49; not resolved.
- Plasma 6.8 release status ("slated" Oct 2026 per a secondary source) was not confirmed; KDE's own post (2025-11-26) states the plan.
- X11 specifics (XInput2, XIM behavior) and TSF/IMM32 effort from primary sources: not examined beyond the pages above.
- GameInput header/COM shape versus `GeneratedComInterface` compatibility: not verified. The GameInput docs page read is the archived GDK copy (updated 2026-12-02, "no longer being updated").
- C# bindings' own AOT status: README/NuGet pages made no AOT claim (flibitijibibo, ppy, edwardgushchin); absence of a claim is not evidence of incompatibility.
- WebGPU/DOM surface creation details (`getContext('webgpu')`, configure/getCurrentTexture) were not read from the spec text in this pass; they belong to the graphics-API ticket.
- MonoGame "Native" backend and its SDL usage not investigated.

## Source index

Fetched 2026-12-10 unless noted.

- SDL: [releases](https://github.com/libsdl-org/SDL/releases), [3.4.22 tag docs/headers](https://github.com/libsdl-org/SDL/tree/release-3.4.22), [wiki GPU category](https://wiki.libsdl.org/SDL3/CategoryGPU)
- GLFW: [releases](https://github.com/glfw/glfw/releases), [changelog](https://www.glfw.org/changelog.html), [news](https://www.glfw.org/docs/latest/news.html), [compat](https://www.glfw.org/docs/latest/compat.html), [input guide](https://www.glfw.org/docs/latest/input_guide.html), [3.5.1 tree](https://github.com/glfw/glfw/tree/3.5.1)
- .NET: [Native AOT](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/), [.NET 11 runtime](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime), [LibraryImport](https://learn.microsoft.com/en-us/dotnet/standard/native-interop/pinvoke-source-generation), [COM generator](https://learn.microsoft.com/en-us/dotnet/standard/native-interop/comwrappers-source-generation), [Blazor WASM native deps](https://learn.microsoft.com/en-us/aspnet/core/blazor/webassembly-native-dependencies), [JS interop](https://learn.microsoft.com/en-us/aspnet/core/client-side/dotnet-interop/), [ObjectiveC namespace](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.objectivec), [CoreCLR-on-WASM epic](https://github.com/dotnet/runtime/issues/121511), [NativeAOT-LLVM](https://github.com/dotnet/runtimelab/tree/feature/NativeAOT-LLVM)
- Windows: [High DPI](https://learn.microsoft.com/en-us/windows/win32/hidpi/high-dpi-desktop-application-development-on-windows), [GameInput](https://learn.microsoft.com/en-us/gaming/gdk/_content/gc/input/overviews/input-overview), [TSF](https://learn.microsoft.com/en-us/windows/win32/tsf/text-services-framework)
- Linux/Wayland: [Wayland protocol](http://wayland.freedesktop.org/docs/book/Protocol.html), [wayland.app](https://wayland.app/protocols/), [KDE blog](https://blogs.kde.org/2025/11/26/going-all-in-on-a-wayland-future/), [GNOME FAQ](https://blogs.gnome.org/alatiera/?p=5198), [GNOME 50 notes](https://release.gnome.org/50/), [Vulkan wayland_surface](https://docs.vulkan.org/refpages/latest/refpages/source/VK_KHR_wayland_surface.html)
- Web: [UI Events](https://www.w3.org/TR/uievents/), [Gamepad](https://www.w3.org/TR/gamepad/), [Pointer Lock 2.0](https://www.w3.org/TR/pointerlock-2/), [EditContext](https://www.w3.org/TR/edit-context/), [WebGPU](https://www.w3.org/TR/webgpu/)
- Ecosystem: [SDL3-CS (flibitijibibo)](https://github.com/flibitijibibo/SDL3-CS), [ppy.SDL3-CS](https://www.nuget.org/packages/ppy.SDL3-CS), [SDL3-CS NuGet](https://www.nuget.org/packages/SDL3-CS), [Silk.NET](https://github.com/dotnet/Silk.NET), [MonoGame releases](https://github.com/MonoGame/MonoGame/releases), [emscripten#25404](https://github.com/emscripten-core/emscripten/issues/25404)
