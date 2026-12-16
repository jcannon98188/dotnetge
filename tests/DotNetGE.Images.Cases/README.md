# DotNetGE.Images.Cases

The image Cases: a triangle from a WGSL shader compiled by our own Shader Compiler, drawn through the RHI on the Vulkan Backend and read back (ADR 0008, ADR 0009, ADR 0020).

- Role: the first end-to-end rendering slice. Each scene (`Scenes`) is a WGSL file under `shaders` drawn as three vertices over a cleared 64 by 64 target.
- Covers: the shape is checked by hand-worked probes (the apex is at the top, so the Backend's clip-space flip is right; interpolated colors match barycentric weights) and by a golden under `goldens` within a named per-scene tolerance (`tolerances.json`); and an execution differential runs the same WGSL through Tint, compiles it to SPIR-V, and executes both modules on the same adapter, which must agree.
- Goldens: made by the Vulkan reference Backend (recorded on Mesa lavapipe) and never updated by a Case; `record-goldens` on the Host is the only writer. A failing comparison leaves the actual picture and a difference mask in `artifacts/images`.
- Tint: the `tint` Oracle of `eng/oracles/manifest.json`. A missing Oracle skips the Case on a developer machine and fails CI. Dawn publishes no linux-arm64 Tint, so the differential is skipped there.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Images.Vulkan`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Rhi`, `DotNetGE.Rhi.Vulkan`, `DotNetGE.Shaders.Compiler`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`, `DotNetGE.Text`
