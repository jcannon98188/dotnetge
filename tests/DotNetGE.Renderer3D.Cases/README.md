# DotNetGE.Renderer3D.Cases

The 3D Renderer's suite: its logic by value and through the command stream of the null Backend, tested through the public API only.

- Role: ADR 0020's "Renderer logic on the null Backend, asserted on the recorded Command Stream", on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Renderer3D.Cases.Host` and `.Host.Wasm`).
- Covers: `MeshBatcher` (frustum culling including a mesh that straddles the edge, render layers, opaque grouping by material, blended order, submeshes, material overrides, the viewport map) against values worked out by hand; `MeshRenderer` through the passes, pipelines, binds, dynamic offsets, draws and buffer writes it records (the shadow pass, the object index of each draw, camera order, clear or load, partial viewports, the transient textures it rents and returns, material bind group reuse, `Dispose`, and the floating-point target and tone-mapping resolve of ADR 0036: the lit pipelines' format, the resolve's blend, the exposure written as two to the power of the camera's stops, and the target, bind group and buffer made once); and `MeshSystems` (what is gathered from a World, Interpolated meshes, light directions and colours, the Render System end to end).
- The models are real: a glTF written in memory is imported and baked by the Content Build and loaded by the Graphics loaders (`BakedModels` and `GltfBuilder`, linked from the Graphics and Content Cases).
- Tolerances: `tolerances.json`, each with its reason (DNGE0024 rejects a tolerance of 0).
- Not covered here: pixels. The Vulkan image Cases (`tests/DotNetGE.Images.Cases`) draw the PBR scenes, with and without the sun's shadow and with the camera's exposure raised a stop, on a software adapter and compare them with goldens, after probes worked out through the tone-mapping curve.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Renderer3D`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Platform.Headless`, `DotNetGE.Renderer3D`, `DotNetGE.Rhi`, `DotNetGE.Rhi.Null`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
