---
kind: ticket
title: "Mobile and console platform facts: runtimes, lifecycle, input, compression and public constraints"
status: resolved
type: research
tags: [mobile, console]
created: 2026-12-15
updated: 2026-12-15T04:39:24Z
---

## Question

Gather primary-source facts the mobile and console design-for review waits on. Facts only; no decision.

- .NET 11 on iOS and Android: NativeAOT and Mono status, JIT restrictions (iOS forbids it), trimming limits; what is publicly documented about .NET on consoles (vendor SDKs are under NDA and not available to the project; record only what is public).
- SDL3 on iOS and Android: main-callbacks and lifecycle model (suspend, resume, low memory, terminate), safe-area and display-insets APIs, on-screen keyboard and text-input behaviour (`SDL_StartTextInput`, IME), touch and pen events, gamepad and haptics support, audio output.
- GPU baselines: iOS Metal, Android Vulkan version coverage and the GLES 3.1 fallback population; the WebGPU compatibility mode facts are already gathered (docs/research/20-webgpu-compatibility-mode.md on branch research/webgpu-compatibility-mode), so only add what changed; texture compression support (ETC2, ASTC) across those platforms.
- Store and platform rules that constrain engine design: dynamic code and JIT rules, background execution limits, storage and memory limits, and thermal and power behaviour that affects a fixed-step Game.
- Whether browsers on iOS and Android change any browser V1 assumption (ADR 0006): worker-hosted WebGPU, pointer lock, audio unlock.

Capture findings per the research skill on a throwaway `research/mobile-and-console` branch.

## Answer

Findings (as of 2026-12-14) are on branch `research/mobile-and-console`, file `docs/research/44-mobile-and-console.md`, commit a162948. Facts only; no decision.

**.NET 11 runtimes**
- CoreCLR replaces Mono on mobile, and Mono is unsupported (build error NETSDK1242).
- **Android:** Release is composite partial ReadyToRun plus JIT. Minimum is API 24. NativeAOT is experimental.
- **iOS:** There is no JIT on Apple device targets. Release is composite full ReadyToRun plus the CoreCLR interpreter. NativeAOT is supported since .NET 9. The docs are MAUI-specific, so applying them to plain `net11.0-ios` and `net11.0-android` is inferred.

**Consoles (public statements only, third-party or undated)**
- The Mono project page describes Xbox JIT in development and Full AOT for release.
- FNA says all its console builds use NativeAOT.
- Microsoft's NativeAOT table lists no console.

**SDL3 3.4.22**
- Main callbacks are optional, and iOS prefers them. `SDL_RunApp` and the iOS animation-callback and event-pump functions are alternatives.
- Lifecycle has six events: terminating, low memory, will/did enter background, will/did enter foreground.
- iOS and Android forward committed text as diffed Backspace key presses and text. By source reading, no composition events are sent. iOS shifts the view frame for the keyboard instead of changing the safe area.
- Touch and pen events and gamepad rumble exist.

**GPU baselines**
- **Android:** Vulkan 1.1 or higher covers about 89 to 90% of devices. GLES 3.2 covers 94.6%. The data is from 2025-11-24, the newest available.
- **iOS:** ETC2 and ASTC are available from Apple2 (A8). BC is available on all Apple9 and later GPUs.

**Store and platform rules**
- **Apple:** Guideline 2.5.2 bars downloading code that changes app functionality. Metal work is blocked after backgrounding.
- **Google Play:** 16 KB page support is required from 2027-02-01. New apps and updates must target API 36 from 2026-08-31. The base module limit is 500 MB.
- **Thermal:** `ProcessInfo.ThermalState` has four levels. Android's `getThermalHeadroom` is available from API 30.

**Mobile browsers (against ADR 0006)**
- iOS Safari 26 has WebGPU, including in workers, but no pointer lock.
- Chrome Android has WebGPU from version 121 and pointer lock from version 144.
- All iOS browsers use WebKit by default.
- iOS Safari's own audio-unlock rules were not read.

**Unverified:** Apple memory and frame-pacing numbers, and the Android Doze primary pages. The Apple Metal feature tables were read from a locally extracted text dump of the PDF.
