# DotNetGE.Renderer3D

The 3D Renderer (ADR 0010, ADR 0011, ADR 0023): a forward PBR renderer for glTF models, written as an ordinary Render System on the Graphics foundation.

- Layer: `src/` (runtime).
- ADRs: 0010, 0011 (see `docs/adr/`), 0023 (glTF).
- Target: net11.0. API tier: unstable (`[UnstableApi]`).
- `MeshBatcher` (frustum and render-layer culling, opaque draws grouped by material, blended draws far to near), `MeshRenderer` (a depth pass for the first directional light's shadow, then one pass per camera in camera order, into a target the caller gives), `MeshSystems.Create` (the Render System that gathers `MeshInstance`s, cameras and lights from a World; Interpolated meshes are drawn between their last two Fixed Update positions).
- `PbrShader` and `ShadowShader` are WGSL source: glTF's metallic-roughness model (Cook-Torrance, GGX), the four material textures, alpha mask and blend, double-sided; the ambient light, one directional light with a 3 by 3 filtered shadow map and up to eight point lights. Engine shaders ship precompiled (ADR 0009): a Game takes the SPIR-V or DXIL from its build, and the browser Backend takes the source (`Module()`).
- Skinning and morph targets (ADR 0028): a candidate with a `MeshDeformation` (the Render System makes one from a `SkinnedMesh`, the Skin Palette of its skeleton and the `MorphWeights`) is drawn by separate skinned pipelines, made on first use from the optional `PbrShader.SkinnedModule()` and `ShadowShader.SkinnedModule()` given to the `MeshRenderer` constructor, in both the lit and the shadow pass: the morph targets' deltas first, then linear-blend skinning by up to four joints, read from two storage buffers (the frame's palette blocks and the skin's per-vertex data). Without the skinned modules a deformed mesh is drawn in its bind pose. `MeshBatcher.LocalBounds` gives culling, blended-draw order and the shadow fit a box that holds the deformed mesh (the morph reach, then the box carried by each joint the skin uses).
- Render state (ADR 0035): lit pipelines cull back faces (counter-clockwise is the front) and a double-sided material is drawn by a pipeline that does not cull, made on first use; the shadow map is a `Depth32Float` texture drawn by a depth-only pipeline with a hardware depth bias, so `ShadowShader` has no fragment stage.
- Limits: blended draws write depth; an alpha-masked mesh casts an opaque shadow; one shadow map per Frame, fitted to the bounding sphere of the casters; the occlusion texture and sampler wrap modes are ignored; no tone mapping, no instancing, no mirrored (negative-determinant) transforms, which reverse the winding and so are culled the wrong way round.
- Tests: `tests/DotNetGE.Renderer3D.Cases` (the batcher by value, the renderer by its recorded Command Stream on the null Backend) and, for pixels, the PBR and skinned scenes of `tests/DotNetGE.Images.Cases` (goldens on a software adapter).
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Graphics`
