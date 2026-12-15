# Research 44: Mobile and console platform facts

Ticket: `engine-architecture/44`. Research date: 2026-12-14. Facts only; no recommendations or decisions.

Question: what do primary sources say about .NET 11 on iOS and Android (runtimes, JIT, trimming, public console facts), SDL3 on iOS and Android (lifecycle, safe area, text input, touch and pen, gamepad, audio), GPU and texture-compression baselines on iOS and Android, the store and platform rules that constrain engine design (dynamic code, background execution, memory, thermal), and whether iOS and Android browsers change any browser V1 assumption of ADR 0006?

Not repeated here: WebGPU compatibility mode (restriction list, Chrome 146 shipping, Android 10+ ANGLE and Android 12+ Vulkan reach), see `docs/research/20-webgpu-compatibility-mode.md` on branch `research/webgpu-compatibility-mode`. macOS and Metal beyond what iOS needs (ticket 43, branch `research/metal-and-macos`). Vendor console SDKs under NDA: only publicly documented statements are recorded, and each is attributed to its publisher.

ADRs read from `main`: 0006, 0007, 0008, 0016 (section 10 only lists where sourced facts sit next to ADR wording; it draws no conclusion).

All web sources were fetched on 2026-12-14 unless stated. "Updated" is the date printed on the page where there is one. Marking: **[V]** verified in the named primary source; **[I]** inferred by me from a primary source (reading source code, or applying a statement to a case it does not name); **[U]** unverified (secondary, or not fetched).

## 1. Sources

| Id | Source | Date / version |
|---|---|---|
| S1 | MS Learn, What's new in .NET 11, https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/overview | updated 2026-12-01 |
| S2 | MS Learn, What's new in the .NET 11 runtime, https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime | updated 2026-12-10 |
| S3 | MS Learn, Native AOT deployment overview, https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/ | updated 2026-12-03 |
| S4 | MS Learn, Native AOT on iOS-like platforms, https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/ios-like-platforms | updated 2026-12-04 |
| S5 | MS Learn, .NET MAUI Native AOT deployment, https://learn.microsoft.com/en-us/dotnet/maui/deployment/nativeaot | updated 2026-12-02 |
| S6 | MS Learn, .NET MAUI runtimes and compilation (.NET 11 moniker), https://learn.microsoft.com/en-us/dotnet/maui/deployment/runtimes-compilation | updated 2026-10-13 |
| S7 | MS Learn, What's new in .NET MAUI for .NET 11, https://learn.microsoft.com/en-us/dotnet/maui/whats-new/dotnet-11 | updated 2026-12-07 |
| S8 | .NET Blog, "MAUI moves to CoreCLR in .NET 11", https://devblogs.microsoft.com/dotnet/dotnet-maui-moves-to-coreclr-in-dotnet-11/ | 2026-05-13 |
| S9 | .NET Blog, "CoreCLR progress and Mono timeline", https://devblogs.microsoft.com/dotnet/coreclr-progress-and-mono-timeline-dotnet-maui/ | 2026-07-14 |
| S10 | Mono project, Xbox Series X\|S page, https://www.mono-project.com/docs/about-mono/supported-platforms/xbox-series-x-s/ | undated |
| S11 | FNA docs, Appendix B: FNA on Consoles, https://fna-xna.github.io/docs/appendix/Appendix-B:-FNA-on-Consoles/ | undated; a third-party project's statement |
| S12 | MonoGame issue #8194, https://github.com/MonoGame/MonoGame/issues/8194 | created 2024-02-22, closed 2026-05-01; third-party discussion |
| S13 | SDL 3.4.22 source and READMEs, tag `release-3.4.22` (tag published 2026-12-01; latest release on 2026-12-14), https://github.com/libsdl-org/SDL/tree/release-3.4.22 . Files read: `include/SDL3/SDL_{events,video,main,touch,pen,hints,gamepad,haptic,joystick,audio,system}.h`, `docs/README-{android,ios,platforms,main-functions,highdpi}.md`, `src/video/uikit/{SDL_uikitviewcontroller.m,SDL_uikitwindow.m,SDL_uikitvulkan.m}`, `src/video/android/{SDL_androidkeyboard.c,SDL_androidwindow.c,SDL_androidvulkan.c}`, `src/core/android/SDL_android.c`, `android-project/.../SDLInputConnection.java`, `src/joystick/{apple/SDL_mfijoystick.m,android/SDL_sysjoystick.c}`, `src/audio/{coreaudio/SDL_coreaudio.m,aaudio/SDL_aaudio.c,openslES/SDL_openslES.c}` | tag 3.4.22 |
| S14 | Android dashboards, https://developer.android.com/about/dashboards | Vulkan and GLES tables: 28-day window ending 2025-11-24 (API 23+); the page was the newest data available on 2026-12-14 |
| S15 | Android Developers, Android Vulkan Profile (formerly Baseline Profile), https://developer.android.com/ndk/guides/graphics/android-baseline-profile | AVP 2025 announcement; device data "from October 2025" |
| S16 | Android Developers, Getting started with Vulkan, https://developer.android.com/ndk/guides/graphics/getting-started | undated |
| S17 | Android Developers, Vulkan pre-rotation, https://developer.android.com/games/optimize/vulkan-prerotation | undated |
| S18 | Apple, Metal Feature Set Tables PDF, https://developer.apple.com/metal/Metal-Feature-Set-Tables.pdf (same document served at https://developer.apple.com/metal/capabilities/) | dated "October 23, 2026" in the PDF footer. I extracted its text with a local script (the fetch tool could not render the PDF); tables are therefore read from a text dump |
| S19 | Apple, `MTLGPUFamily`, https://developer.apple.com/documentation/metal/mtlgpufamily (read through Apple's JSON endpoint) | undated |
| S20 | Apple, `MTLDevice.supportsBCTextureCompression`, https://developer.apple.com/documentation/metal/mtldevice/supportsbctexturecompression | undated |
| S21 | Apple, Preparing your Metal app to run in the background, https://developer.apple.com/documentation/metal/preparing-your-metal-app-to-run-in-the-background | undated |
| S22 | Apple, App Store Review Guidelines, https://developer.apple.com/app-store/review/guidelines/ | "Last updated: October 16, 2026" |
| S23 | Apple, `com.apple.developer.kernel.increased-memory-limit`, https://developer.apple.com/documentation/bundleresources/entitlements/com.apple.developer.kernel.increased-memory-limit | undated |
| S24 | Apple, `ProcessInfo.ThermalState`, https://developer.apple.com/documentation/foundation/processinfo/thermalstate-swift.enum | undated |
| S25 | Android Developers, ADPF Thermal API, https://developer.android.com/games/optimize/adpf/thermal | undated |
| S26 | Android Developers, Support 16 KB page sizes, https://developer.android.com/guide/practices/page-sizes | undated |
| S27 | Android Developers, Target API level requirements for Google Play, https://developer.android.com/google/play/requirements/target-sdk | undated; states deadlines in 2026 |
| S28 | Play Console Help, App size limits, https://support.google.com/googleplay/android-developer/answer/9859372 | undated |
| S29 | MDN browser-compat-data, `api/GPU.json`, `api/WorkerNavigator.json`, `api/OffscreenCanvas.json`, `api/Element.json`, `api/Document.json`, `api/Navigator.json`, https://github.com/mdn/browser-compat-data/tree/main/api | `main`, read 2026-12-14. Entries whose value is `"mirror"` are derived from the upstream browser by BCD convention (for example iOS Safari mirrors desktop Safari) |
| S30 | WebKit blog, WebKit Features in Safari 26.0, https://webkit.org/blog/17333/webkit-features-in-safari-26-0/ | 2025-09-15 |
| S31 | MDN, Pointer Lock API, https://developer.mozilla.org/en-US/docs/Web/API/Pointer_Lock_API | last modified 2025-09-18 |
| S32 | MDN, Autoplay guide, https://developer.mozilla.org/en-US/docs/Web/Media/Guides/Autoplay | last modified 2026-09-10 |
| S33 | Chrome for Developers, Autoplay policy, https://developer.chrome.com/blog/autoplay | undated (describes Chrome 71 and the April 2018 change) |
| S34 | ADRs 0006, 0007, 0008, 0016 on `main` | commit `bbbcf81` |

## 2. .NET 11 on iOS and Android

### 2.1 Runtimes

- .NET 11 is generally available [V, S1, updated 2026-12-01]. The .NET blog dates the release 2026-11-10 [U: from a search snippet, not re-fetched].
- On mobile, CoreCLR replaces Mono. Mono is not supported for .NET 11 and later; CoreCLR is the default on Android, iOS and Mac Catalyst [V, S6]. Setting `UseMonoRuntime=true` fails the build with `NETSDK1242`; Mono-only properties were removed [V, S7].
- S8 (2026-05-13) described a Mono opt-back through servicing; S9 (2026-07-14) says that as of Preview 6 CoreCLR is the only runtime for MAUI mobile and the Mono property was removed. S6 and S7 agree with S9. S8 is superseded [V].
- NativeAOT is an opt-in publish alternative on all targets and is labelled experimental on Android [V, S6]. S3's support table lists iOS Arm64, iOSSimulator, tvOS and MacCatalyst as supported (no longer experimental) and Android x64, Arm64 and Arm as "Experimental, no built-in Java interop". S3 lists no console target [V].
- NativeAOT on Apple platforms exists since .NET 9, enabled with `PublishAot` plus `PublishAotUsingRuntimePack`; RIDs `ios-arm64`, `iossimulator-*`, `tvos-*`, `maccatalyst-*` [V, S4].
- All of S4 to S7 are written for MAUI and the Apple/Android workloads. The engine's plain `net11.0-ios` and `net11.0-android` TFMs without MAUI are covered only by inference from these pages [I].

### 2.2 JIT and dynamic code

- iOS, Mac Catalyst and tvOS device targets do not use a JIT because Apple restrictions prevent dynamically generated native code; the CoreCLR interpreter is always enabled on iOS [V, S6, S7]. Debug is CoreCLR plus composite partial ReadyToRun plus interpreter; Release is composite full ReadyToRun plus interpreter [V, S6].
- `DynamicCodeSupport` defaults to `true` for CoreCLR on iOS, tvOS and Mac Catalyst (the interpreter runs dynamically generated MSIL, `RuntimeFeature.IsDynamicCodeSupported` is true, and `System.Reflection.Emit` is kept in trimmed output) and `false` for NativeAOT [V, S6].
- Android: Debug is CoreCLR plus JIT; Release is CoreCLR plus composite partial ReadyToRun plus JIT. ReadyToRun on Android requires `PublishTrimmed=true` (warning `XA0119` otherwise); full ReadyToRun via `MauiEnableFullReadyToRun=true`; `TrimMode=partial` is the default [V, S6]. A JIT runs on Android (`libclrjit.so` ships in the APK) [V, S6].
- NativeAOT includes no interpreter and no JIT; `UseInterpreter` and `MtouchInterpreter` apply only to Mono, which is unsupported in .NET 11 [V, S5].
- .NET 11 adds cached interface dispatch for non-JIT platforms such as iOS, with up to 200x faster dispatch in the cited benchmark [V, S2].
- Apple guideline 2.5.2: apps "may not ... download, install, or execute code which introduces or changes features or functionality of the app"; educational code-teaching apps are excepted in limited circumstances [V, S22]. The guideline does not mention JIT, interpreters or managed runtimes by name [V, S22]. Guideline 4.7 permits HTML5 and JavaScript mini apps, streaming games, plug-ins and emulator downloads under extra rules (4.7.1 to 4.7.5, not read) [V, S22 for the 4.7 lead-in only].

### 2.3 Trimming and NativeAOT limits

- NativeAOT limitations: no dynamic loading (`Assembly.LoadFrom`), no `System.Reflection.Emit`, requires trimming, `System.Linq.Expressions` is interpreted, all generic instantiations over structs are pregenerated, and not all runtime libraries are trim-annotated [V, S3]. S5 adds that loading assemblies at runtime is unsupported and reflection is limited.
- NativeAOT mobile diagnostics: heap analysis unsupported; EventPipe and DiagnosticServer over TCP/IP unsupported; the managed debugger does not work after publishing but lldb does [V, S5].
- On Android a NativeAOT build is a single `.so`; a CoreCLR build ships `libcoreclr.so`, `libclrjit.so`, `libmonodroid.so` and `libassembly-store.so` [V, S6].

### 2.4 Platform floors and OS-interaction changes

- MAUI for .NET 11 raises the minimum Android API from 21 to 24 (Android 7.0) as of Preview 3; Android x86 is unsupported; `armeabi-v7a` remains supported [V, S7]. Xcode 26.4 is supported; minimum Mac Catalyst deployment target is 17 [V, S7]. Apple Arm64 minimum is M1-class, unchanged [V, S2].
- Advisory file locking is disabled by default on iOS and tvOS to avoid OS termination when the app enters the background; `FileShare` restrictions are therefore not enforced by locks there. Restore with `DOTNET_SYSTEM_IO_DISABLEFILELOCKING=0` or `System.IO.DisableFileLocking=false` [V, S1, S2].
- In-process crash report logging is available on mobile; `dotnet test` supports Android and iOS projects [V, S1].
- CoreCLR WASM re-link works and NativeAOT for WASM exists in .NET 11 [V, S2]. Blazor WebAssembly stays on Mono [V, S9]. (Context for ADR 0006; not a mobile fact.)
- dotnet/runtime issue #112748 (the CoreCLR interpreter, described as based on the Mono interpreter for platforms that block runtime code generation) was seen only on a mirror, not on github.com [U].

## 3. Public facts about .NET on consoles

Only statements by the named publishers; nothing about NDA content.

- Xbox Series X|S: the Mono project page says an SDK lets C# apps run in the Game Partition with .NET Standard 2 APIs; development uses Mono's JIT, release builds use Mono Full AOT (LLVM); access is by a sign-up form and requires ID@Xbox enrolment or an Xbox Account Manager [V, S10; the page is undated and describes Mono, not .NET 11].
- FNA (a third-party project) states: "All console builds use NativeAOT as the runtime"; bootstrapping uses SDL3's `SDL_RunApp`; the page covers Xbox GDK, Nintendo Switch and PlayStation; Xbox GDK source is public but requires a signed GDK Agreement with Microsoft; Switch and PlayStation documentation is private under NDA; PlayStation shaders must be precompiled [V, S11 for what FNA says; FNA is not the platform holder].
- MonoGame issue #8194 (third-party, 2024-02-22 to 2026-05-01): a comment says Mono was ported to only some consoles; a maintainer said on 2024-10-13 that Switch uses NativeAOT; in February 2025 Xbox native was described as "almost" running; one unnamed platform had a "political/legal" blocker (which platform is not stated) [V that the comments exist, S12; the technical claims inside are unconfirmed by a platform holder, U].
- Microsoft's NativeAOT support table (S3) lists no console target [V].
- Not found in a primary source: a Microsoft, Sony or Nintendo statement of .NET 11 support on PlayStation or Switch [U: absence of evidence in the sources fetched].

## 4. SDL3 3.4.22 on iOS and Android

### 4.1 Platform coverage and entry model

- `README-platforms.md` lists Android, iOS, tvOS and visionOS. iOS builds with the iOS 14.2 SDK and deploys to iOS 11.0 and later [V, S13 `README-ios.md`]. Android needs SDK 35 or newer and NDK r15c or newer; SDL's own minimum is API 21 (the .NET 11 floor is 24, S7) [V, S13 `README-android.md`].
- iOS: SDL provides `main`, creates the app delegate and runs the UIKit run loop (`SDL_MAIN_NEEDED`). Android: the entry is `SDLActivity.java` calling an exported `SDL_main` (`SDL_MAIN_EXPORTED`) [V, S13 `SDL_main.h`].
- Main callbacks (`SDL_MAIN_USE_CALLBACKS`: `SDL_AppInit`, `SDL_AppIterate`, `SDL_AppEvent`, `SDL_AppQuit`) are optional: the header comment says no platform requires them "at the moment". `README-main-functions.md` says Emscripten requires them and iOS "prefers" them (return from `main` immediately, the system then signals each frame) [V, S13].
- `SDL_RunApp(argc, argv, mainFunction, reserved)` supports a custom `main` with `SDL_MAIN_HANDLED`; `SDL_EnterAppMainCallbacks` also exists; `SDL_SetiOSAnimationCallback(window, interval, callback, param)` and `SDL_SetiOSEventPump` exist for iOS without main callbacks [V, S13]. FNA uses `SDL_RunApp` to bootstrap NativeAOT on consoles [V, S11].
- `SDL_HINT_MAIN_CALLBACK_RATE` sets the iterate rate in Hz or `"waitevent"`; it is ignored on some platforms and when `SDL_main` is used [V, S13].
- Returning from main on Android makes the Java side call `Activity.finish()`. `SDL_HINT_ANDROID_ALLOW_RECREATE_ACTIVITY` defaults to 0: the app starts fresh, calls `exit()` on return from main, and static data is reinitialised [V, S13].

### 4.2 Lifecycle events

| SDL event | iOS trigger | Android trigger |
|---|---|---|
| `SDL_EVENT_TERMINATING` | `applicationWillTerminate` | `onDestroy` |
| `SDL_EVENT_LOW_MEMORY` | `applicationDidReceiveMemoryWarning` | `onTrimMemory` |
| `SDL_EVENT_WILL_ENTER_BACKGROUND` | `applicationWillResignActive` | `onPause` |
| `SDL_EVENT_DID_ENTER_BACKGROUND` | `applicationDidEnterBackground` | `onPause` |
| `SDL_EVENT_WILL_ENTER_FOREGROUND` | `applicationWillEnterForeground` | `onResume` |
| `SDL_EVENT_DID_ENTER_FOREGROUND` | `applicationDidBecomeActive` | `onResume` |

[V, S13 `SDL_events.h`.]

- `SDL_events.h` says these events must be handled in a callback set with `SDL_AddEventWatch()`; the READMEs say `SDL_SetEventFilter`; the reason given is that the OS may give no processing time after the event is delivered. With main callbacks they arrive in `SDL_AppEvent` [V, S13].
- iOS: after `DID_ENTER_BACKGROUND` the app has about 5 seconds to save state or be terminated (SDL README statement; Apple's own number not fetched) [V that SDL says it, S13; U against Apple documentation].
- Android: no GL or render calls once `WILL_ENTER_BACKGROUND` is delivered; set the render target to NULL. After `DID_ENTER_FOREGROUND` the graphics context may be lost, so handle `SDL_EVENT_RENDER_DEVICE_RESET` [V, S13]. `SDL_HINT_ANDROID_BLOCK_ON_PAUSE` defaults to 1, so the event loop blocks while paused [V, S13].
- Apps that own their app delegate can feed SDL the same events with `SDL_OnApplicationWillTerminate`, `...DidReceiveMemoryWarning`, `...WillEnterBackground`, `...DidEnterBackground`, `...WillEnterForeground`, `...DidEnterForeground` and `...DidChangeStatusBarOrientation` (all since 3.2.0, thread-safe) [V, S13 `SDL_system.h`]. Whether a .NET iOS host would use this path is an inference [I].
- Apple, independently of SDL: iOS and tvOS restrict a background app's GPU access; command buffers a queue tries to schedule after the app moves to the background are not executed and fail with `MTLCommandBufferError.notPermitted`; the app should stop sending Metal work on deactivation and, in `applicationDidEnterBackground`, call `waitUntilScheduled()` on the last committed buffer of each queue [V, S21].

### 4.3 Safe area and display

- `SDL_GetWindowSafeArea(window, SDL_Rect*)` (since 3.2.0, main thread only) and `SDL_EVENT_WINDOW_SAFE_AREA_CHANGED` exist. Both the UIKit view (`SDL_uikitview.m`, reading `safeAreaInsets`) and Android (`SDL_androidwindow.c`, `onNativeInsetsChanged`) call `SDL_SetWindowSafeAreaInsets` [V for the Android call path; the UIKit call was seen via the symbol and is I, S13].
- Also: `SDL_GetDisplayUsableBounds`, `SDL_GetCurrentDisplayOrientation`, `SDL_EVENT_DISPLAY_ORIENTATION`, `SDL_HINT_ORIENTATIONS` (space-separated `LandscapeLeft`, `LandscapeRight`, `Portrait`, `PortraitUpsideDown`; set before init), `SDL_HINT_IOS_HIDE_HOME_INDICATOR` [V, S13].
- Android 15: windows extend under notches and system bars; the README directs apps to `SDL_GetWindowSafeArea` [V, S13].
- iOS: window and mouse coordinates are in points, so use `SDL_GetWindowSizeInPixels`; a `UILaunchScreen` Info.plist key is required for full-size windows; only a single full-size window is supported [V, S13 `README-ios.md`, `README-highdpi.md`].
- Vulkan on Android: Android 10 and later return `VK_SUBOPTIMAL_KHR` from `vkQueuePresentKHR` when the display orientation changes; before Android 10 the app polls `vkGetPhysicalDeviceSurfaceCapabilitiesKHR` or uses `onNativeWindowResized`, which fires only for 90-degree changes; matching `preTransform` to `currentTransform` and a fixed identity-orientation swapchain extent avoids the compositor rotation pass (Google measured 1 to 3 ms frame-time hits and about 40 percent higher GPU frequency without it on a Pixel 4 XL) [V, S17].

### 4.4 Text input and IME

- API: `SDL_StartTextInput` enables `SDL_EVENT_TEXT_INPUT` and `SDL_EVENT_TEXT_EDITING` and, "on some platforms", shows the screen keyboard and/or activates an IME. `SDL_StartTextInputWithProperties` takes type, capitalisation, autocorrect, multiline and `SDL_PROP_TEXTINPUT_ANDROID_INPUTTYPE_NUMBER`. Also `SDL_SetTextInputArea(rect)`, `SDL_ClearComposition`, `SDL_HasScreenKeyboardSupport`, `SDL_ScreenKeyboardShown`, events `SDL_EVENT_SCREEN_KEYBOARD_SHOWN` and `SDL_EVENT_SCREEN_KEYBOARD_HIDDEN`, hints `SDL_HINT_ENABLE_SCREEN_KEYBOARD` ("auto" shows the keyboard only when no physical keyboard is attached; "0"; "1") and `SDL_HINT_RETURN_KEY_HIDES_IME` [V, S13].
- iOS implementation (`SDL_uikitviewcontroller.m`) [I, from reading source]: the keyboard is backed by a hidden `UITextField`; text is forwarded only when `markedTextRange == nil`, that is after composition is committed; committed text is diffed into Backspace key presses plus `SDL_SendKeyboardText`; when the keyboard covers `textInputRect` SDL shifts the view frame (`updateKeyboard`) and does not report a safe-area change; shown and hidden events come from `keyboardDidShow` and `keyboardDidHide`.
- Android implementation (`SDLInputConnection.java`) [I, from reading source]: `commitText`, `setComposingText` and `deleteSurroundingText` all end in `updateText()`, which diffs the editable against the last committed string, sends backspaces for removed code points and sends the rest through `nativeCommitText`; a FIXME in the source notes it does not handle grapheme clusters; Enter can be routed to hide the keyboard.
- In the 3.4.22 UIKit and Android files read, no call to `SDL_SendEditingText` exists [V for the files listed in S13; a GitHub code search of the `main` branch likewise found callers only in the Linux ibus/fcitx, X11, Cocoa, Windows and Wayland backends, U against the 3.4.22 tag]. By inference, `SDL_EVENT_TEXT_EDITING` composition events are not produced on iOS or Android in 3.4.22 [I].

### 4.5 Touch and pen

- `SDL_EVENT_FINGER_DOWN`, `_UP`, `_MOTION`, `_CANCELED`: x, y, dx, dy and pressure are normalised to 0..1 (not clamped); timestamps in nanoseconds; fields `touchID`, `fingerID`, `windowID` [V, S13 `SDL_events.h`, `SDL_touch.h`].
- `SDL_EVENT_PINCH_BEGIN`, `_UPDATE`, `_END` exist and carry a scale [V, S13].
- Pen events (`PEN_PROXIMITY_IN`/`OUT`, `PEN_DOWN`/`UP`, `PEN_BUTTON_DOWN`/`UP`, `PEN_MOTION`, `PEN_AXIS`) carry window-relative float x and y; a `pen_state` field was added in 3.4.16 and `device_type` in 3.4.18 [V, S13].
- `SDL_HINT_TOUCH_MOUSE_EVENTS` defaults to "1" (touch synthesises mouse events); `SDL_HINT_MOUSE_TOUCH_EVENTS` is the reverse. iPad Bluetooth mice send touch events by default unless `UIApplicationSupportsIndirectInputEvents` is true (default true from iOS 17). Android Back is delivered as `SDL_SCANCODE_AC_BACK` when `SDL_HINT_ANDROID_TRAP_BACK_BUTTON` is set [V, S13].

### 4.6 Gamepad, haptics, audio, graphics, storage

- iOS gamepads go through MFi/GameController (`SDL_mfijoystick.m`) with `CHHapticEngine` for rumble (iOS 13 and later). `SDL_JOYSTICK_HIDAPI` is off by default on iOS and needs CoreBluetooth plus an Info.plist key [V, S13].
- Android has its own joystick backend (`SDL_sysjoystick.c`); rumble goes through JNI (`Android_JNI_HapticRumble`) where the device `can_rumble`; the button count is hard-coded to 36 [V, S13]. `src/haptic` has android and darwin directories [V, S13]. `SDL_gamepad.h` provides rumble, trigger rumble and sensor APIs [V, S13].
- Audio: iOS uses CoreAudio; `SDL_AUDIO_CATEGORY` defaults to "ambient" on iOS and macOS, which is silenced by the mute switch ("playback" is the alternative); set before opening a device. Android backends are AAudio and OpenSL ES; `SDL_ANDROID_LOW_LATENCY_AUDIO` defaults to 1 [V, S13].
- Graphics: SDL loads a Vulkan Portability library on iOS (UIKit Vulkan support, `libvulkan.dylib` or MoltenVK) and loads EGL/GLES on Android; `SDL_VIDEO_METAL_AUTO_RESIZE_DRAWABLE` exists [V, S13].
- Storage: on iOS the bundle is read-only; use `SDL_GetUserFolder` and `SDL_GetPrefPath`. Android has internal, external and cache paths and APK assets are compressed by default [V, S13]. Android helpers: `SDL_GetAndroidSDKVersion`, `SDL_IsChromebook`, `SDL_IsDeXMode`, `SDL_IsTablet`, `SDL_IsTV`, `SDL_RequestAndroidPermission` [V, S13].

## 5. GPU baselines

### 5.1 iOS (Apple GPUs)

- Metal GPU family by chip, from the feature tables dated 2026-10-23 [V, S18]: A8-series Apple2; A9 and A10 Apple3; A11 Apple4; A12 Apple5; A13 Apple6; A14 Apple7; A15 and A16 Apple8; A17 Pro and A18-series Apple9; A19-series Apple10. (M-series: M1 Apple7, M2 Apple8, M3 and M4 Apple9, M5 Apple10, M6 Apple11.) `MTLGPUFamily` has cases `apple1` to `apple11`, `metal3`, `metal4`; the `common*`, `mac*` and `macCatalyst*` cases are deprecated; the enum is available from iOS 13 [V, S19].
- The tables list Metal 3 and Metal 4 as the "Metal" column for every chip from A14 (Apple7) on, and "Metal" for A8 to A13 [V, S18]. How to map Metal versions to iOS versions was not extracted [U].
- SDL's iOS Vulkan path is Vulkan Portability over Metal via SDL's loader (section 4.6) [V, S13].

### 5.2 Android (Vulkan and GLES)

- Vulkan on Android needs Android 7.0 (API 24) or later; Google recommends GameActivity over NativeActivity [V, S16].
- Distribution (S14; Vulkan and GLES tables are a 28-day window ending 2025-11-24, API 23 and later; the page is the newest data available on 2026-12-14, about a year before the research date):

| Vulkan version | Handheld | All devices |
|---|---|---|
| None | 7.37% | 8.85% |
| 1.0.3 | 3.86% | 3.82% |
| 1.1 | 62.09% | 60.52% |
| 1.3 | 26.01% | 26.22% |
| 1.4 | 0.67% | 0.59% |

| OpenGL ES version | Handheld | All devices |
|---|---|---|
| 2.0 | 0.49% | 1.91% |
| 3.0 | 0.86% | 0.80% |
| 3.1 | 0.39% | 2.62% |
| 3.2 | 98.24% | 94.64% |

- Android Vulkan Profiles share of active Vulkan devices (data from October 2025): AVP 2021 95.5%, AVP 2022 86.5%, AVP 2025 80.1% [V, S15]. AVP 2021 includes ASTC and ETC compressed textures, `VK_EXT_swapchain_colorspace` and `sampleRateShading`; AVP 2022 adds full Vulkan 1.1, `shaderInt16`, `VK_ANDROID_external_memory_android_hardware_buffer`, `VK_KHR_driver_properties` and `VK_KHR_create_renderpass2`; AVP 2025 adds `VK_KHR_external_memory_fd`, `VK_KHR_vulkan_memory_model`, `VK_KHR_shader_float_controls`, `VK_EXT_host_query_reset` and more pixel formats (packed `A2B10G10R10`, `B10G11R11_UFLOAT`, `B4G4R4A4`) [V, S15]. Apps declare requirements via `android.hardware.vulkan.version` and `android.hardware.vulkan.level` [V, S14].
- "GLES 3.1 fallback population", read against S14: devices whose highest GLES is 3.1 are 0.39% of handhelds and 2.62% of all devices; devices at 3.0 or 2.0 total 1.35% of handhelds and 2.71% of all devices; devices reporting no Vulkan are 7.37% of handhelds and 8.85% of all devices [V as arithmetic on S14 rows]. Mapping these to research 20's compatibility-mode reach (Android 10+ via ANGLE) is not attempted here.
- No change was found against research 20 for the WebGPU compatibility-mode facts; this ticket did not re-fetch research 20's sources [U].

### 5.3 Texture compression

| Format | iOS (Apple GPU families) | Android |
|---|---|---|
| PVRTC | Apple2 and later [V, S18] | not listed in S15 |
| ETC2 / EAC ("EAC/ETC pixel formats") | Apple2 and later [V, S18] | "ETC" in AVP 2021 [V, S15] |
| ASTC (LDR) | Apple2 and later [V, S18] | "ASTC" in AVP 2021 [V, S15] |
| ASTC HDR | listed as "Not available" for the earliest columns of the pixel-format table, available later; the exact first family was not recovered from the text dump [U, S18] | not stated in S15 |
| BC1 to BC7 | Apple9 and later on all GPUs; "some GPU devices" in Apple7 and Apple8 families support BC on iPadOS; check `MTLDevice.supportsBCTextureCompression` (iOS 16.4 and later API) [V, S18, S20] | not stated in S15 |
| Lossy texture compression (Metal, framebuffer-level) | Apple8 and later [V, S18] | n/a |
| "Universal texture compression" | Apple10 [V, S18] | n/a |

- Apple lists compressed volume texture formats from Apple3 [V, S18].
- Android hardware-level ETC2 and ASTC guarantees (GLES 3.0 and 3.2, Vulkan optional features) were not fetched from Khronos or Android primary pages in this ticket [U].

## 6. Store and platform rules

### 6.1 Dynamic code and executable content

- Apple: see 2.2 (guideline 2.5.2; the iOS target has no JIT, the CoreCLR interpreter handles dynamically generated MSIL) [V, S22, S6].
- Google Play: no equivalent clause was read in this ticket; Android release builds ship a JIT (S6) [U for Play policy text on dynamic code].

### 6.2 Background execution

- Apple guideline 2.5.4: "Multitasking apps may only use background services for their intended purposes: VoIP, audio playback, location, task completion, local notifications, etc." [V, S22]. Guideline 2.4.2 says apps should not "rapidly drain battery, generate excessive heat, or put unnecessary strain on device resources" [V, S22].
- GPU access in the background is restricted on iOS and tvOS (section 4.2) [V, S21].
- SDL's lifecycle events and the Android pause behaviour are in 4.1 and 4.2. Android Doze, App Standby, foreground-service rules and Android 12 foreground-service launch restrictions are listed in S27 (Doze and App Standby restrict network access and defer alarms, syncs and jobs; apps targeting Android 12 or later cannot start foreground services from the background except in special cases) [V that S27 states them; the primary Doze pages were not read]. For a foreground game these rules are not exercised until it backgrounds [I].

### 6.3 Memory, storage and size limits

- iOS: the default per-app memory limit is not published as a number in the sources read. The entitlement `com.apple.developer.kernel.increased-memory-limit` (iOS 15 and later, iPadOS 15, visionOS 2.5, tvOS 27.3) tells the system core features may benefit from exceeding the default limit; "An increased memory limit is only available on some device models. Call the `os_proc_available_memory` function to determine the amount of memory available." [V, S23]. SDL maps `applicationDidReceiveMemoryWarning` to `SDL_EVENT_LOW_MEMORY` [V, S13].
- Android 16 KB pages: from Android 15 devices may use 16 KB pages. All apps targeting Android 15 (API 35) or higher must support 16 KB page sizes on 64-bit devices on Google Play; from 2027-02-01 updates that do not support it cannot be released. Requirements include 16 KB ELF segment alignment (NDK r28 and later compile aligned by default; flags `-Wl,-z,max-page-size=16384` for r27 and earlier), 16 KB zip alignment of uncompressed `.so` files (AGP 8.5.1 or later), no hard-coded `PAGE_SIZE`, and RELRO end addresses aligned to 16 KB. A 16 KB backcompat mode exists but is not the recommended state. Custom allocators are advised to scale release thresholds with `sysconf(_SC_PAGESIZE)` [V, S26].
- Google Play target API: from 2026-08-31 new apps and updates must target Android 16 (API 36) or higher (Wear OS and Automotive API 35; TV and XR API 34); existing apps must target API 35 or higher to stay available to new users on newer Android versions; extension requests until 2026-11-01 [V, S27; the page's dates were already in the past on 2026-12-14, and whether the extension window is still open was not checked].
- Google Play size limits (compressed download size): base module 500 MB; individual asset packs 1.5 GB; all modules plus install-time asset packs 4 GB; on-demand and fast-follow asset packs 30 GB cumulative; legacy APK 100 MB; maximum 100 asset packs [V, S28; page undated]. Apple size limits were not fetched [U].
- Storage: iOS bundle is read-only (section 4.6); .NET 11 disables advisory file locking on iOS and tvOS by default (2.4).

### 6.4 Thermal, power and frame pacing

- iOS: `ProcessInfo.ThermalState` has `nominal` ("within normal limits"), `fair` ("slightly elevated"), `serious` ("high") and `critical` ("significantly impacting the performance of the system and the device needs to cool down"); available from iOS 11 [V, S24]. Apple's guidance on responding to each state, Low Power Mode, and ProMotion/`CADisableMinimumFrameDurationOnPhone` pacing were not obtained (the page fetched returned 404) [U].
- Android: `PowerManager.getThermalHeadroom` (API 30, NDK `AThermal_getThermalHeadroom` API 31); `getThermalHeadroom(n)` forecasts n seconds ahead, 0.0 is no throttling and 1.0 is `THERMAL_STATUS_SEVERE`; calling more than once every 10 seconds can return NaN; status levels `NONE`, `LIGHT`, `MODERATE`, `SEVERE`, `CRITICAL`, `EMERGENCY`, `SHUTDOWN`; some devices report `THERMAL_STATUS_NONE` regardless, so Google recommends validating with headroom; Google's stated guidance is that games reduce workload (frame rate, fidelity, resolution, worker threads) before throttling [V, S25]. A listener API (`addThermalStatusListener`, `AThermal_registerThermalStatusListener`) exists [V, S25].
- Android frame pacing (Swappy / Android Frame Pacing library) was not fetched [U].
- Fixed-step relevance: none of the sources above states how a fixed-step loop should behave under thermal throttling; they describe reducing workload [V, S25].

## 7. iOS and Android browsers against ADR 0006 assumptions

- Engine on iOS browsers: App Store guideline 2.5.6: "Apps that browse the web must use the appropriate WebKit framework and WebKit JavaScript"; an entitlement for an alternative engine exists for the EU and Japan (details not read) [V, S22]. So iOS browsers other than entitled EU/Japan apps run WebKit [I from S22].
- WebGPU: WebKit Features in Safari 26.0 (2025-09-15): "WebGPU ... is now shipping in Safari 26.0 for macOS, iOS, iPadOS, and visionOS" [V, S30]. BCD: `GPU` Safari 26 (iOS mirrors, so iOS Safari 26); Chrome Android 121; Firefox Android no; Samsung Internet mirrors Chrome Android without a version in the entry [V, S29]. `WorkerNavigator.gpu` (WebGPU in a worker): Safari 26 (iOS mirrors), Chrome Android 121, Firefox desktop 141 partial (all contexts except service workers), Firefox Android a `"mirror"` entry whose resolved value was not checked (the `GPU` interface itself is "no" on Firefox Android) [V, S29].
- `OffscreenCanvas`: Safari 16.4 (iOS mirrors), Chrome Android mirrors Chrome 69 [V, S29]. Whether an `OffscreenCanvas` can create a `webgpu` context inside a worker on iOS Safari was not separately verified in BCD [U].
- Pointer lock: `Element.requestPointerLock` is "no" on iOS Safari; Chrome for Android 144 (first version); Samsung Internet 3.0; the `unadjustedMovement` option is "no" on iOS Safari and Chrome Android 144 [V, S29]. MDN marks the API as limited availability and not Baseline; lock requires user activation [V, S31]. Behaviour with touch input (as opposed to a mouse on Android) is not documented in the sources read [U].
- Audio unlock: an AudioContext created before user activation starts `suspended`; `resume()` or `start()` after a gesture runs it; Chrome recommends `click`; the Media Engagement Index applies only on desktop, so on mobile playback with sound depends on interaction or home-screen install [V, S33]. MDN says Web Audio `start()` outside a user input event is subject to autoplay rules [V, S32]. iOS Safari's specific rule (which events count, silent-switch behaviour) was not read from a WebKit primary source [U].
- `Navigator.getAutoplayPolicy`: not supported in Chrome or Safari (iOS mirrors Safari); Firefox 112 [V, S29].
- Safari 26.0 adds a new in-place WebAssembly interpreter and WebCodecs `AudioEncoder`/`AudioDecoder`; the post does not mention OffscreenCanvas, pointer lock, SharedArrayBuffer or cross-origin isolation [V, S30].
- Not verified for mobile browsers: single-threaded Mono AOT in a worker, `pointerrawupdate` availability, IME composition events through the DOM shim, and memory limits for a browser tab on iOS [U].

## 8. Facts relevant to NativeAOT and trimming (ADR 0006 rule)

- ADR 0006 requires engine and game code to be NativeAOT- and trim-compatible, verified on Windows and Linux in CI [S34]. Sources here show NativeAOT is supported on iOS (S3, S4) and experimental on Android (S3, S6); CoreCLR (R2R plus interpreter on Apple, R2R plus JIT on Android) is the default on both and runs reflection and `System.Reflection.Emit` (S6) [V].
- NativeAOT on iOS and Android is documented with a runtime pack and trimming requirement (S4, S5); non-MAUI apps are not documented there [I].

## 9. Console-relevant facts from the SDL and .NET sources

- SDL main callbacks and `SDL_RunApp` are the entry points FNA uses for NativeAOT console builds (S11) and the iOS-preferred model in SDL (S13).
- Console `Mono` (Xbox, S10) and `NativeAOT` (FNA's claim, S11; Switch via a MonoGame maintainer, S12) are the two managed runtimes the sources name; Microsoft's own NativeAOT table lists neither (S3).

## 10. Where sourced facts sit next to ADR wording

Listed for the design-for review; no conclusion is drawn.

- ADR 0007 says the desktop layer "does not use SDL's main-callback model, which iOS will need when a mobile target is built". SDL 3.4.22 documents main callbacks as optional on iOS, which "prefers" them, and provides `SDL_RunApp`, `SDL_SetiOSAnimationCallback` and `SDL_SetiOSEventPump` as alternatives (S13).
- ADR 0016 says "text input and IME composition arrive as separate events only while text input is active". SDL 3.4.22 on iOS and Android emits committed text and synthesised Backspace key presses and, by source reading, no composition events (section 4.4, I).
- ADR 0016 says "an on-screen keyboard that covers the Surface is reported as a safe-area inset change". SDL 3.4.22 iOS shifts the view frame instead of updating safe-area insets (4.4, I) and raises `SDL_EVENT_SCREEN_KEYBOARD_SHOWN`/`HIDDEN` events; Android's safe-area insets come from `onNativeInsetsChanged` (4.3).
- ADR 0016 lists "suspend, resume" lifecycle events. SDL provides four background/foreground events plus `TERMINATING` and `LOW_MEMORY` (4.2), and on iOS the Metal GPU work must stop on deactivation (S21).
- ADR 0016 says "no gestures at this layer" and "no synthesis between mouse and touch". SDL 3.4.22 can synthesise mouse from touch by default (`SDL_HINT_TOUCH_MOUSE_EVENTS`, default on) and emits pinch events (4.5).
- ADR 0016 puts the pointer family in "physical Surface pixels". On iOS SDL coordinates are in points unless converted (4.3).
- ADR 0006 says Safari is not a V1 target and Chromium-based browsers are. On mobile: Chrome Android has WebGPU since 121 and in-worker `navigator.gpu`; iOS Safari has both since 26 with no pointer lock; all iOS browsers use WebKit by default (section 7).
- ADR 0006 puts pointer lock and audio unlock in the main-thread shim. Pointer lock is not available on iOS Safari; Chrome Android has it from 144 (S29).

## 11. Unverified, inferred and gaps

- [I] .NET MAUI documentation applied to non-MAUI `net11.0-ios` and `net11.0-android` projects.
- [I] SDL iOS and Android text-input behaviour, safe-area handling on iOS and absence of composition events come from reading the 3.4.22 source files listed in S13; no runtime test was done on a device.
- [U] dotnet/runtime #112748 (seen on a mirror only); the claim that .NET 11 shipped on 2026-11-10.
- [U] Console runtime statements by FNA and MonoGame contributors (S11, S12) are third-party; no platform-holder statement for PlayStation or Switch was found; S10 describes Mono, is undated and is not .NET 11.
- [U] Apple: default memory limit numbers, iOS background task time limits, App Store size limits, ProMotion and frame-rate pacing, Low Power Mode, HDR-ASTC first family, Metal-to-iOS version mapping, any EU/Japan alternative-engine details.
- [U] Android: Doze/App Standby primary pages, foreground-service types, frame pacing (Swappy), scoped-storage primary page, Khronos/Android guarantees for ETC2 and ASTC at the hardware level, whether the 2026-11-01 Play extension is still open.
- [U] The Android dashboard data is dated 2025-11-24; newer data was not found.
- [U] iOS Safari WebKit-specific audio unlock rules, `OffscreenCanvas` WebGPU contexts in iOS workers, iOS tab memory limits.
- Pages marked "undated" give no publication date; read dates are 2026-12-14.
