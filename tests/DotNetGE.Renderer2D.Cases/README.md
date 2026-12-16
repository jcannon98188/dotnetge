# DotNetGE.Renderer2D.Cases

The 2D Renderer's suite: its logic by value and through the command stream of the null Backend, tested through the public API only.

- Role: ADR 0020's "Renderer logic on the null Backend, asserted on the recorded Command Stream", on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Renderer2D.Cases.Host` and `.Host.Wasm`).
- Covers: `SpriteBatcher` (sort order, culling, batching, instance layout, the viewport map, pivots, trim, scale and flips) against independent oracles, including a random-order Case with its seed logged; `SpriteRenderer` through the passes, binds, dynamic offsets, draws and buffer writes it records (camera order, clear or load, partial viewports, buffer growth, page bind group reuse and release, `Dispose`); and `SpriteSystems` (the blend of Interpolated sprites against a double-precision reference, what is left out, the Render System end to end).
- The atlases are real: PNGs made in memory are packed and baked by the Content Build and loaded by the sprite loaders (`SpriteRig`, linked from `tests/DotNetGE.Graphics.Cases`).
- Tolerances: `tolerances.json`, each with its reason (DNGE0024 rejects a tolerance of 0).
- Not covered here: pixels. The Vulkan image Cases (`tests/DotNetGE.Images.Cases`) draw a sprite scene on a software adapter and compare it with a golden.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Renderer2D`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Platform.Headless`, `DotNetGE.Renderer2D`, `DotNetGE.Rhi`, `DotNetGE.Rhi.Null`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
