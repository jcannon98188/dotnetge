---
kind: ticket
title: "Content asset formats: Scenes, sprites, tilemaps, meshes, materials, Emitter Definitions and GUI assets"
status: resolved
type: grilling
blocked_by: [28]
created: 2026-12-11
updated: 2026-12-13T16:38:00Z
---

## Question

Decide the baked and source formats for the spatial and visual content, on top of the asset pipeline core.

Questions to settle:
- The Scene file format, the spawn API, and parent-link remapping when a Scene is spawned into a World, including nested Scenes (ADR 0011).
- Sprite atlas, tilemap (orthogonal, isometric and hex) and mesh and material formats the 2D and 3D Renderers read (ADR 0010).
- Emitter Definitions: the text format that round-trips with the C# model, the build-time bake and generated serialiser, and live reload through stable handles (ADR 0014).
- The Style, Theme and GUI Scene formats (ADR 0012).
- Which formats have a text source form and which are baked only, and how agents and humans author them.

## Comments

From the physics decision (ADR 0019): convex hulls and triangle meshes are baked Assets referenced by Asset Reference from a Collider, built by managed code from source meshes (a mesh marked as collision geometry, or an auto-generated hull from a render mesh). Primitive shapes are inline in the Collider and need no asset. This ticket owns the byte formats.
From the Requirements ticket (ADR 0022): `texture-compression-bc` is the only V1 compressed-texture Feature (ETC2 and ASTC are deferred, and D3D12 can never advertise them). A Target Profile that bakes BC textures has to contribute that Feature as a required Requirement to the merged set, or the Game could start on an adapter it cannot read its own textures on; decide how a profile contributes Requirements.

## Answer

Decided in ADR 0023 (GLOSSARY.md gains Sub-asset, Scene Instance, Material, Sprite, Atlas, Tilemap, Collision Mesh).

- **Authoring.** One text syntax (JSON with comments and trailing commas, shared reader/writer, generated JSON Schemas) for every format we define: `.scene`, `.material`, `.theme`, `.emitter`, `.atlas`, `.import`. PNG, glTF 2.0 and Tiled TMJ/TSJ are imported as-is. Collision shapes, packed atlas pages and Shader Modules are baked only. Plain-data models have generated serialisers, so the C# and text paths produce the same value; a C# Scene builder needs no bake.
- **Sub-assets.** Asset Id = hash(path + "#" + fragment); the catalog nests sub-assets.
- **Scenes.** Baked after the C# compile into a descriptor-keyed, archetype-grouped form (Snapshot style); rebaked only when its own text or a Component it uses changes; migration by descriptor diff in the dev launcher only, a named failure in shipped builds. Optional unique local names; nested Scenes with value-only overrides; remap of parent link and every Entity field; outside references and cycles fail the build. `Spawn` is a Command Buffer op returning a reserved root handle, pending until the Scene is Ready, with `SceneSpawned`/`SceneSpawnFailed` Events; destroying the root destroys the instance. Text fields are literal or String Table key. Server spawn assigns Network Ids; Clients never spawn replicated Scenes.
- **Textures.** PNG plus `.import`; default sampler preset on the texture, overridable per Material binding. Launcher sets `TextureCompression=BC|None`; BC (BC7/BC5/BC4/BC6H) is the default for the V1 profiles and the Requirements generator adds `texture-compression-bc` from it; no dual bake.
- **Sprites and atlases.** Sprite = page rect, trim offset, original size, pivot, optional 9-slice borders and normal-map companion. Explicit `.atlas` packs loose images per profile; sheets packed by other tools (TexturePacker-style JSON, Aseprite JSON) are imported without repacking; rotated frames rejected; build-time importers add more formats.
- **Tilemaps.** Tiled only; chunked layers over a tileset with a merged static shape set for Physics2D; immutable at runtime in V1.
- **Meshes.** glTF only; interleaved WebGPU vertex formats; tangents generated when missing; skins and clips baked as plain data for the animation ticket.
- **Collision geometry.** Declared in the mesh `.import`, baked as sub-assets, referenced by Colliders.
- **Materials.** `.material` = Shader + values checked against reflection + closed render-state set; Variant resolved by the generated selector; no per-Entity overrides in V1.
- **Emitter Definitions.** Same blittable model on both paths; bounded keyframe lists baked; one runtime function builds the GPU lookup tables.
- **GUI.** No separate GUI Scene format. `.theme` holds Styles with per-state overrides and single `base`; typed `StyleId` resolved by the active Theme; fallback to `default`.
