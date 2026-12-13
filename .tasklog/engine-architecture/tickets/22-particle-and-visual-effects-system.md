---
kind: ticket
title: Particle and visual-effects system
status: resolved
type: grilling
blocked_by: [12]
created: 2026-12-11
updated: 2026-12-11T19:34:49Z
---

## Question

Particles are in V1. Decide how they work, given the split in ADR 0010 (shared rendering foundation, separate optional 2D and 3D Renderers), unmanaged Components in archetype chunks (ADR 0002), deterministic serial-equivalent Systems (ADR 0003), WebGPU-shaped RHI with compute in the Baseline (ADR 0008) and WGSL Shaders (ADR 0009).

Questions to settle:
- Shared particle system on the rendering foundation, one per Renderer, or a third optional package?
- Simulation on the CPU, on the GPU with compute, or both; what the browser Backend and the null Backend do.
- ECS model: an emitter Component on an Entity, with particles as pooled data (GPU buffers or chunk arrays) rather than one Entity each; how that fits ADR 0002.
- Determinism, Snapshots, Reload and replication: are particles cosmetic and excluded, or reproducible from a seed?
- How particles take part in 2D lighting and 3D shading, sorting and blending, and how they use Cameras and Render Layers.
- V1 feature scope: emitter shapes, forces, sprite sheets and animation, trails, collision with the world (physics is still in the fog), sub-emitters.
- How particle effects are authored in code and stored as assets, without a visual editor.

## Answer

Decided in a grilling session (all 16 questions agreed). Core call in ADR 0014; vocabulary (Particle, Emitter, Emitter Definition) in GLOSSARY.md; ADR 0010's open particle consequence now points at ADR 0014.

**Scope and packaging.** Particles only; other visual effects (decals, bloom/emissive, screen-space effects, ribbon trails) stay beyond V1. A third optional package depends only on the rendering foundation, so one Emitter Definition works under the 2D Renderer, the 3D Renderer, both or a custom one.

**Simulation.** GPU-only, compute-simulated, cosmetic, never read back in a running Game. The null Backend simulates nothing. Anything gameplay-relevant is an Entity, not a Particle.

**ECS model.** An Emitter is an unmanaged Component on an Entity playing one Emitter Definition (asset handle, play state, emitter time, seed) at the Entity's Transform. Each Emitter gets a fixed-capacity ring slice of one budgeted GPU pool; no slice means no spawn plus a dev warning; the pool never grows. Completion modes: loop, once, once-then-destroy via Command Buffer.

**Time, Snapshots, replication.** Emitters advance in the Update Phase by variable time under the Time Service; the GPU step runs in the Render Phase. Emitter Components are ordinary for Snapshots, Reload and replication, Particle contents are never in a Snapshot, Emitters are not replicated, and a restore resumes with an empty pool. The Game's observable state (Entity set, once-then-destroy timing) is computed only on the CPU from the Definition, so it is identical on every Backend including the null one.

**GPU structure.** One uber simulation kernel with V1 features as runtime parameters; Variants only for the draw Shader's unlit, lit-2D and lit-3D forms; one dispatch per Frame over a CPU-written per-Emitter table; one instanced draw per Emitter over full slice capacity with dead slots collapsed in the vertex stage; no atomics, indirect arguments or readback. Counter-based hash randomness (seed, spawn index, stream) lets a test-only managed CPU reference simulator reproduce the kernel for conformance checks against every non-null Backend within a tolerance.

**Rendering.** Alpha, premultiplied and additive blend (pipeline state). Each Definition is unlit (default) or lit: 2D flat sprites sampling the 2D lights, 3D simple diffuse from the 3D lights, no shadows or normal maps, via lighting WGSL modules each Renderer publishes. An Emitter is sorted as one item (2D layer, Z, Y; 3D transparent pass by origin distance), depth-tested without writing depth, no per-Particle sorting, culled by Definition-declared bounds, and drawn by every Camera that sees it from the same buffers.

**V1 features.** Shapes: point, line, rectangle or box, disc, sphere, cone. Rate and burst spawning. Per-Particle start values as constants or ranges. Over-lifetime curves for colour, size, alpha and speed. Forces: constant acceleration, drag, turbulence. Camera-facing or sprite quads with optional velocity stretching, flipbook sprite sheets, world or local simulation space, analytic plane colliders (bounce, slide, kill). Author-written particle Materials (draw Shader plus parameter struct) are allowed; simulation is engine-owned with no author code. Trails are a world-space Emitter on a moving Entity with stretched quads.

**Authoring and reload.** One Definition describes one emitter; compound visuals are Scenes of several Entities with Emitters. A Definition is a blittable plain-data model with bounded curves and gradients baked to GPU lookup tables, built in C# (primary) or written as a text asset that round-trips with the same model; format, bake and serialiser belong to the asset pipeline. Edits apply to live Emitters through the stable handle: parameter changes from the next Frame, capacity or Material changes restart that Emitter.

**Deferred.** Sub-emitters, ribbon trails, mesh Particles, soft Particles, per-Emitter GPU sorting, collision with the physics world or depth buffer, custom simulation code, prewarm.
