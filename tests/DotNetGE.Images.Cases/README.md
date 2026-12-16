# DotNetGE.Images.Cases

The image Cases: a triangle from a WGSL shader compiled by our own Shader Compiler, a sprite scene drawn by the 2D Renderer and a GUI scene drawn by the GUI Renderer, all drawn through the RHI on the Vulkan Backend and read back (ADR 0008, ADR 0009, ADR 0010, ADR 0020).

- Role: the first end-to-end rendering slice. Each scene (`Scenes`) is a WGSL file under `shaders` drawn as three vertices over a cleared 64 by 64 target.
- Sprite scene (`SpriteScene`): real PNGs packed and baked into a pixel-art atlas by the Content Build, loaded by the sprite loaders, and drawn by the `SpriteRenderer` with its own WGSL compiled by our Shader Compiler: placement, nearest sampling, mirroring, sort layers, alpha blending and a second camera in a viewport (ADR 0010). Everything sits on whole pixels so the picture is the same on every rasterizer; `SpriteCases` checks texels worked out from the geometry as well as the golden.
- GUI scene (`GuiScene`): a tree of nodes laid out by the real layout pass and drawn by the `GuiRenderer` with its own WGSL compiled by our Shader Compiler, into a 160 by 96 target of exact 8-bit colours: buttons in three states with Lato text, a progress bar, a scroll area that clips its items and draws its bar, and an image node (ADR 0012). `GuiCases` checks texels worked out from the layout as well as the golden.
- Covers: the shape is checked by hand-worked probes (the apex is at the top, so the Backend's clip-space flip is right; interpolated colors match barycentric weights) and by a golden under `goldens` within a named per-scene tolerance (`tolerances.json`); and an execution differential runs the same WGSL through Tint, compiles it to SPIR-V, and executes both modules on the same adapter, which must agree.
- Goldens: made by the Vulkan reference Backend (recorded on Mesa lavapipe) and never updated by a Case; `record-goldens` on the Host is the only writer. A failing comparison leaves the actual picture and a difference mask in `artifacts/images`.
- Tint: the `tint` Oracle of `eng/oracles/manifest.json`. A missing Oracle skips the Case on a developer machine and fails CI. Dawn publishes no linux-arm64 Tint, so the differential is skipped there.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Images.Vulkan`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Gui`, `DotNetGE.Gui.Renderer`, `DotNetGE.Platform.Headless`, `DotNetGE.Renderer2D`, `DotNetGE.Rhi`, `DotNetGE.Rhi.Vulkan`, `DotNetGE.Shaders.Compiler`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`, `DotNetGE.Text`
