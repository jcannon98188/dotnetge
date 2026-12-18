---
kind: feature
packages: DotNetGE.Renderer3D, DotNetGE.Conformance.Rhi
---
The 3D Renderer's `MeshRenderer` batches (ADR 0037): instances that share a mesh and an override material get consecutive slots of the frame's object buffer and are drawn by one instanced `DrawIndexed` per run, in the lit pass and in the shadow pass. Blended draws and deformed meshes stay single draws. A scene of ten thousand identical-mesh instances that took ten thousand draws now takes one for each mesh. The RHI and the shaders are unchanged. Within a material the opaque draws are ordered by group rather than by the candidates' order, which changes nothing in a picture except where two surfaces are at exactly the same depth.

`MeshRenderStats` gained `Instances` and `ShadowInstances` (the instances the draws drew), so its constructor takes five arguments: the two new ones default to 0. `MeshRenderer.InstancingEnabled` (on by default) turns batching off for a Case or a golden that compares the two.

The Conformance Suite gained three Cases (`InstanceCases`) that pin instanced indexed draws on every Backend that executes: the instance count, the first instance and `instance_index`, and a first index with a base vertex and a first instance together, with an `Instance` shader module for each Backend. The image Cases gained the instancing scene (ten thousand instances, a golden, and the batched picture held against the unbatched one).
