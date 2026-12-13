---
kind: ticket
title: 2D and 3D split and scene model
status: resolved
type: grilling
blocked_by: [10]
created: 2026-12-11
updated: 2026-12-11T04:37:35Z
---

## Question

How do 2D and 3D coexist? Decide whether they share one renderer or are separate pipelines over the same RHI, the scene/transform/camera model in ECS terms, the render-graph or frame-structure approach, and what 2D-specific (sprites, batching, tilemaps) and 3D-specific (meshes, materials, lighting) primitives V1 includes.

## Comments

Round 1 agreed with the user (session 1):
- Shared foundation (RHI, Graphics Service, camera, transform, visibility, Shader and bind-layout use, asset handles) with separate 2D and 3D renderers as ordinary Render Systems in optional packages, mixable in one World and camera. The 2D renderer owns its own shader-based lighting (user request).
- One 3D-capable Transform family for 2D and 3D: LocalTransform (pos Vec3, rot quat, scale Vec3), generated WorldTransform from a Parent Component via a propagation System; no Transform2D.
- No runtime Scene object; World is the only container; a Scene is a stored, nestable set of Entities spawned into a World (added to GLOSSARY.md). File format and spawn API deferred to the asset pipeline.
Round 2 still open: Camera, transform interpolation, coordinate conventions, frame structure/render graph, V1 2D primitives, 2D lighting, V1 3D scope.

## Answer

Decided in a grilling session (all questions agreed). Core calls are in ADR 0010 (Renderers, Cameras, frame structure) and ADR 0011 (Transform family, conventions, interpolation); vocabulary (Scene, Transform, Camera, Render Layer, Renderer) is in GLOSSARY.md.

**Split.** A shared foundation (Graphics Service, Cameras, Transforms, visibility, Shader and bind-layout use, asset handles) with a separate 2D Renderer and 3D Renderer, each a set of ordinary Render Systems in an optional package. Mixable in one World and one Camera; replaceable by authors.

**Scene model.** No runtime Scene object; World is the only container. A Scene is a stored, nestable set of Entities spawned into a World (no separate prefab concept). File format, spawn API and Entity-handle remapping belong to the asset pipeline.

**Transform.** One 3D-capable Transform family for 2D and 3D (local Transform plus generated world Transform from a parent-link Component; no Transform2D). Right-handed, Y up, camera looks down -Z, 1 unit = 1 metre; 2D world space has the same axes; screen space is top-left, Y down. Interpolation is opt-in via a Tag, interpolating the world Transform with the Interpolation Alpha.

**Cameras.** A Component with perspective or orthographic projection (2D = orthographic with pixels-per-unit and a resize policy), target Surface or offscreen texture, viewport, draw order and a Render Layer mask; several Cameras render in order.

**Frame structure.** No render graph in V1. Passes are Systems in engine-defined System Sets ordered by ADR 0003; Backends insert barriers (ADR 0008); transient targets come from a Graphics Service pool keyed by size and format.

**V1 scope, 2D Renderer.** Sprites (atlas regions, flip, tint, pivot, 9-slice, sort by layer then Z then Y), automatic batching by atlas, Shader and blend mode with instance data in storage buffers, immediate-mode debug shapes, and tilemaps in chunks with animated tiles that cover orthogonal, isometric and hex grids. 2D lighting is in V1 and lives in the 2D Renderer as WGSL Shaders: point, spot, directional and ambient lights, normal-mapped lit sprites and tiles, and shadows from polygon occluders; lit or unlit is chosen by sprite material, with a fixed light cap set at build. Emissive and bloom are deferred.

**V1 scope, 3D Renderer.** Forward rendering with MSAA (deferred and clustered shading later), indexed meshes, glTF-style metallic-roughness materials (a Material is a Shader plus a generated parameter struct), directional, point and spot lights, cascaded directional and spot shadow maps, a simple environment or skybox for ambient light, CPU frustum culling, and HDR with tonemapping as the one built-in post-process. Skinning waits for the animation fog; GI, SSAO, bloom, decals and LOD are later.

**Particles.** In V1 (user decision), but their design is the separate ticket "Particle and visual-effects system": whether shared or per-Renderer, CPU or GPU, and the ECS model.

**Elsewhere.** Text drawing is in the GUI ticket; sprite animation in the animation fog.
