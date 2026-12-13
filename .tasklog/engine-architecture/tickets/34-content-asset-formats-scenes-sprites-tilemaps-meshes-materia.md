---
kind: ticket
title: "Content asset formats: Scenes, sprites, tilemaps, meshes, materials, Emitter Definitions and GUI assets"
status: open
type: grilling
blocked_by: [28]
created: 2026-12-11
updated: 2026-12-11
---

## Question

Decide the baked and source formats for the spatial and visual content, on top of the asset pipeline core.

Questions to settle:
- The Scene file format, the spawn API, and parent-link remapping when a Scene is spawned into a World, including nested Scenes (ADR 0011).
- Sprite atlas, tilemap (orthogonal, isometric and hex) and mesh and material formats the 2D and 3D Renderers read (ADR 0010).
- Emitter Definitions: the text format that round-trips with the C# model, the build-time bake and generated serialiser, and live reload through stable handles (ADR 0014).
- The Style, Theme and GUI Scene formats (ADR 0012).
- Which formats have a text source form and which are baked only, and how agents and humans author them.
