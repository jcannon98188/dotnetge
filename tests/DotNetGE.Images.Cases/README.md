# DotNetGE.Images.Cases

The image Cases: a triangle from a WGSL shader compiled by our own Shader Compiler, and a sprite scene drawn by the 2D Renderer, both drawn through the RHI on the Vulkan Backend, and the triangles also on the Direct3D 12 Backend, and read back (ADR 0008, ADR 0009, ADR 0010, ADR 0020).

- Role: the first end-to-end rendering slice. Each scene (`Scenes`) is a WGSL file under `shaders` drawn as three vertices over a cleared 64 by 64 target.
- Sprite scene (`SpriteScene`): real PNGs packed and baked into a pixel-art atlas by the Content Build, loaded by the sprite loaders, and drawn by the `SpriteRenderer` with its own WGSL compiled by our Shader Compiler: placement, nearest sampling, mirroring, sort layers, alpha blending and a second camera in a viewport (ADR 0010). Everything sits on whole pixels so the picture is the same on every rasterizer; `SpriteCases` checks texels worked out from the geometry as well as the golden.
- Covers: the shape is checked by hand-worked probes (the apex is at the top, so the Backend's clip-space flip is right; interpolated colors match barycentric weights) and by a golden under `goldens` within a named per-scene tolerance (`tolerances.json`); and an execution differential runs the same WGSL through Tint, compiles it to SPIR-V, and executes both modules on the same adapter, which must agree.
- Goldens: made by the Vulkan reference Backend (recorded on Mesa lavapipe) and never updated by a Case; `record-goldens` on the Host is the only writer. A failing comparison leaves the actual picture and a difference mask in `artifacts/images`.
- Direct3D 12: `D3D12Cases` draws the same scenes through the Direct3D 12 Backend (the WGSL lowered to DXIL by our managed DXIL backend, on WARP by default) and compares them with the Vulkan goldens within the `d3d12-` tolerances of `tolerances.json`, plus the same hand-worked probes. Direct3D 12 links a vertex output to a fragment input by register, so a fragment input that reads a varying must also name the position (see `shaders/colored_triangle.wgsl`).
- Adapters: `DOTNETGE_IMAGE_ADAPTER` picks `software` (the default where one exists), `hardware` or an exact adapter name, for both Backends. A Backend without an adapter skips its Cases, unless `DOTNETGE_REQUIRE_VULKAN=1` or `DOTNETGE_REQUIRE_D3D12=1` demands it.
- Tint: the `tint` Oracle of `eng/oracles/manifest.json`. A missing Oracle skips the Case on a developer machine and fails CI. Dawn publishes no linux-arm64 Tint, so the differential is skipped there.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Images.Vulkan`, which also runs the Direct3D 12 Cases); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Platform.Headless`, `DotNetGE.Renderer2D`, `DotNetGE.Rhi`, `DotNetGE.Rhi.D3D12`, `DotNetGE.Rhi.Vulkan`, `DotNetGE.Shaders.Compiler`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`, `DotNetGE.Text`
