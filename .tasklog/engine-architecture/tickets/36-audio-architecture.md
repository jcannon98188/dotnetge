---
kind: ticket
title: Audio architecture
status: open
type: grilling
blocked_by: [27]
created: 2026-12-11
updated: 2026-12-11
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
