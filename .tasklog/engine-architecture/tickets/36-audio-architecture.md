---
kind: ticket
title: Audio architecture
status: resolved
type: grilling
blocked_by: [27]
created: 2026-12-11
updated: 2026-12-13T18:20:29Z
---

## Question

Decide how audio fits the engine under the standing constraints (managed-first, NativeAOT and trim-safe, browser audio lives on the main-thread half of the Platform Layer).

Questions to settle:
- The audio Service: V1 scope (playback, mixing, buses, spatialisation, streaming versus fully loaded clips).
- Where it runs and how it is driven: native audio threads on desktop, the main-thread half with an AudioWorklet in the browser, and what the Platform Layer interface must provide.
- Backend binding: SDL3 audio or our own bindings, and what native dependencies that adds (ADR 0007).
- Decoding formats and whether decoders are managed, and how audio assets are baked (the asset pipeline core is a separate ticket).
- ECS integration: Components, Systems, Events, and what the Snapshot and replication say about playing sounds.
- Headless and null behaviour, and how audio is tested.

## Answer

Audio is an optional package (ADR 0025) whose Audio Service resolves every Voice on the Game thread (spatialisation, Bus gains and ducking from a baked Mixer asset, priority culling) and sends an Audio Backend one blittable Audio Command batch per Frame, with completions returned through a lock-free queue and published as ECS Events. Backends only mix: the Software Backend (managed mixer, allocation-free, on SDL3's audio callback via a layer-supplied Audio Sink), the WebAudio Backend (browser, driven from the Shim, immune to worker stalls), a Null Backend (headless default, completions on the virtual clock) and an Offline Backend (renders PCM on Step for tests). The Platform Layer gains one optional audio capability (Sink or full Backend), and a missing device or a browser Audio Lock is never a Start-up Failure. V1 scope: voices with volume, pitch and pan, a Bus tree with ducking, 2D and 3D positional sources with stereo, 5.1 and 7.1 panning, one Audio Listener, clips and streams. Formats are WAV, FLAC and Ogg Vorbis through our own managed decoders (native libraries as oracles only, no encoder in V1); Audio Clips are decoded to PCM16 at load and Audio Streams decoded in budgeted chunks on the Game thread. Audio is cosmetic: Components snapshot and replicate as usual, Voices never do, a Reload reconciles Voices from Components, and Play is dropped during Prediction re-runs. Oracles: bit-exact FLAC and WAV, 1 LSB Vorbis, scalar-identical SIMD mixer, WebAudio compared within a named tolerance.
