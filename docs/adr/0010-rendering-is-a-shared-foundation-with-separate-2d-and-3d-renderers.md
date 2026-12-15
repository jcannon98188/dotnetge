# Rendering is a shared foundation with separate 2D and 3D Renderers and no render graph

Rendering above the RHI splits into a shared foundation (the Graphics Service, Cameras, Transforms, visibility, Shader and bind-layout use, asset handles) and two Renderers, a 2D Renderer and a 3D Renderer. Each Renderer is a set of ordinary Render Systems in an optional package, and the core engine mandates neither. Both can run in one World against one Camera, for example a 3D scene with a 2D overlay, and are ordered like any other Systems. Lighting is a feature of each Renderer, written as Shaders: the 2D Renderer lights sprites and tiles with its own 2D lights, independent of the 3D Renderer. We chose this over one mesh-based renderer because 2D batching, tilemaps and 2D lighting want different data and algorithms from 3D culling, materials and shadows. We chose it over two disjoint stacks because Cameras, Transforms, assets and Shaders would be duplicated and mixing 2D and 3D would break. Because a Renderer is only Systems, authors can replace either one. Authors who expect a single "everything is a mesh" pipeline will find two.

There is no render graph in V1. A Renderer's passes (shadow, opaque, transparent, post-process) are Systems in engine-defined System Sets, ordered by the normal before/after rules (ADR 0003). Backends already insert barriers (ADR 0008), so authors declare no dependencies between passes. Transient render targets, such as shadow maps and HDR buffers, come from a pool in the Graphics Service keyed by size and format and reused per Frame. A Camera is a Component on an Entity with a Transform: perspective or orthographic projection (a 2D Camera is orthographic), a target that is the Surface or an offscreen texture, a viewport, a draw order, and a layer mask that selects which Entities it draws. Several Cameras render in order, each into its own target.

## Considered Options

- **One unified renderer where sprites are textured quads**: one code path, but poor batching, awkward tilemaps and 2D lighting, and every sprite pays for 3D machinery.
- **Two disjoint stacks, each with its own Cameras, Transforms and assets**: clean separation, but duplicated foundations and no mixing of 2D and 3D in one World.
- **A mandatory Renderer in the core engine**: simpler to document, but headless Games and custom Renderers would carry code they never use. Networking is optional for the same reason (ADR 0005).
- **A render graph (frame graph) with automatic pass culling and memory aliasing**: saves memory and removes unused passes, but adds a second scheduling system next to ADR 0003's, for gains the Backends' own barrier tracking and a texture pool mostly cover in V1.

## Consequences

- The scheduler's System Sets for render passes are part of the Renderer packages' public contract.
- The Graphics Service owns a transient-texture pool, which the RHI itself does not have.
- If post-processing chains later need pass culling or memory aliasing, a render graph can be added on top of Render Systems without changing the RHI.
- Particles are in V1 as a third optional package on this foundation, simulated on the GPU (ADR 0014). Each Renderer publishes a lighting WGSL module that the particle Shaders import, and the Graphics Service and both Renderers' transparent ordering must treat an Emitter as one drawable item.
- Amended by ADR 0028: animation is a fourth optional package that depends only on this foundation. The foundation owns the plain-data `Sprite`, `SkinnedMesh` and `MorphWeights` Components and the Skin Palette contract; each Renderer owns its drawing Systems, the skinned and morph Shader Variants and the GPU palette buffer, and with the Animation package absent skinned meshes draw in bind pose.
- Amended by ADR 0029: the Transform family (ADR 0011) and its propagation System are owned by `Core`, not by this foundation, because physics and a headless server need Transforms without rendering code; the foundation uses Transforms but does not own them.
