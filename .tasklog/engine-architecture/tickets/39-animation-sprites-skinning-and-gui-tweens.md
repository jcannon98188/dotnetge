---
kind: ticket
title: "Animation: sprites, skinning and GUI tweens"
status: open
type: grilling
blocked_by: [34]
created: 2026-12-11
updated: 2026-12-11
---

## Question

Decide how animation works, picking up what the V1 Renderers deferred (ADRs 0010 and 0012).

Questions to settle:
- Sprite animation (flipbook and clip playback) and mesh skinning: Components, Systems, assets, and whether they live in the Renderer packages or a separate animation package.
- A general animation model (clips, curves, state machines or not) versus built-in cases only, and how it drives the GUI's built-in tweens.
- Fixed versus variable update, interpolation (ADR 0011), Snapshots, replication and Prediction.
- Skinning on the GPU and the Backend features it needs.
- How animation data is baked (the content formats ticket) and reloaded.
