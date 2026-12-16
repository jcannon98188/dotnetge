---
kind: ticket
title: Audio Service and offline mixing
status: resolved
blocked_by: [6, 11]
tags: [ready-for-agent]
created: 2026-12-15
updated: 2026-12-15T22:51:15Z
---

## Question

Parent spec: `engine-architecture/spec` (ADRs 0025, 0033).

**What to build:** The Audio Service, the Mixer asset, WAV decoding, the Null and Offline Backends, and the pause-all command issued in the final `Suspending` Frame and undone on `Resumed`.

**Acceptance criteria**
- [ ] Offline mixing output matches a reference mix within named tolerances.
- [ ] The audio pause-all Case passes: no audio replays after the final Frame.
- [ ] `AudioLockChanged` fires on platform-denied output.

## Answer

Merged into integration/engine-v1-build (fb9188d); build.cmd ci exit 0. Audio Service with offline mixing, Null and Offline Backends, Audio Sources/Listener, pause-all, AudioLockChanged on simulated platform-denied output; 55 Audio Cases pass on CoreCLR, NativeAOT and Mono WASM. Mix matches an in-Case reference within mix-sample 2e-6. Not done: SIMD mix path (ADR 0019 scalar-equality claim untested), committed golden PCM, Content.Importers wiring, Software/WebAudio Backends (ticket 47), FLAC/Vorbis/streaming (ticket 46), device fallback. Core lacks Transform, ECS Events and Service injection, so Audio carries its own positions, polls an AudioService.Events list, and the Game calls AudioService.Update each Frame. No real audio device involved.
