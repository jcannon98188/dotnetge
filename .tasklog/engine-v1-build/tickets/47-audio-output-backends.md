---
kind: ticket
title: Audio output Backends
status: resolved
blocked_by: [13, 27, 45]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-16T15:41:58Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0025, 0033).

**What to build:** The Software mixer Backend on SDL3 audio for desktop and the WebAudio Backend for the browser, with the widened Audio Lock.

**Acceptance criteria**
- [ ] The Software Backend plays through SDL3 audio on a CI runner with a dummy audio driver and matches the offline mix.
- [ ] The WebAudio Backend produces output in headless Chromium after a user gesture and reports the Audio Lock before it.
- [ ] The `[UnmanagedCallersOnly]` mixer callback uses no JIT-dependent paths.

## Answer

Implemented on integration/engine-v1-build, merged as 7ddfb32 (clean). Full `.\build.cmd ci` on the merged tip exited 0 on the first run. Audio output Backends: a Software Backend on SDL3 audio (dummy driver in CI) that matches the offline mix, and a WebAudio Backend. The Audio suite passed 76/76 on CoreCLR, NativeAOT and Mono WASM; Audio.Browser ran 9 Cases through a real `AudioContext` in headless Chromium (Audio Lock reported before a gesture while the context stays suspended; after a trusted click the lock lifts and sound reaches the output; voice completions and pause-all checked; 5 scenes on an `OfflineAudioContext` match the Offline Backend within the named `webaudio-sample` tolerance of 2e-7, worst difference one float ulp); Audio.Browser.Engine ran 31 Cases under Node. The `[UnmanagedCallersOnly]` mixer callback is allocation-free and lock-free. The change fragment is `changes/0047-audio-output-backends.md`, kind `spi`.

Carry-over and unverified:
- No real sound card or speaker output; only the browser graph, clock and output tap were checked.
- WASM audio Cases ran on the interpreter (no wasm-tools workload); the Launcher.Browser lane skipped on this machine.
- The Chromium Cases share one page and one user activation, so the lock Case must run first.
