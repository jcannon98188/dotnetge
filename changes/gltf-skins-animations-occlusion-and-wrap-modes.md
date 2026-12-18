---
kind: spi
packages: DotNetGE.Animation, DotNetGE.Graphics, DotNetGE.Renderer3D
---
Imports glTF skins and animations and applies occlusion textures and sampler wrap modes (ADR 0036). All of it is `[unstable]`.

The Content Build's glTF importer now bakes a skeleton for each glTF skin (`model.glb#skeletons/Name`), an animation clip for each animation (`#clips/Name`) and a skin for each mesh placed with one (`#skins/MeshName`), through `SkeletonImporter`, `AnimationClipImporter` and `SkinImporter`, into the formats `DotNetGE.Animation` and `DotNetGE.Graphics` already load. `GltfImportSettings.RootMotion` chooses whether a clip keeps its root joint's motion in the pose (`Keep`, the default, and the clip has the bytes it had) or bakes it as root motion (`Extract`): `AnimationClip` gets `HasRootMotion` and `RootDelta`, the pose holds the root where the clip starts, and the `Animator` exposes each Frame's move as `RootPosition` and `RootRotation` for the game to apply with `ApplyRootMotion`. Nothing moves an Entity automatically.

`DotNetGE.Graphics`: a material (format version 2, `DNMT`) carries a fifth texture, the occlusion texture, with its strength, and the wrap mode of each axis of each texture (`MaterialWrapKind`), because glTF puts the sampler on the reference to the texture and so a sampler belongs to the material. A version 1 material is refused by the reader; bake content again. An image used for purposes that need different bakes (colour and linear data) is now a build error naming the material.

`DotNetGE.Renderer3D`: the `MeshRenderer` binds the occlusion texture beside the other four and reads each texture through a sampler made for the material's wrap modes (one per distinct pair, made on first use). The occlusion texture's red channel scales the ambient light by `1 + strength * (occlusion - 1)` and not the direct lights. Skinned meshes are not batched or instanced: each instance is one draw with its own palette block over one skin bind group per skin.

Checks: an imported, animated glTF drawn in three poses is compared with a golden recorded on Vulkan (Mesa lavapipe) and with the D3D12 Backend on WARP, where it is texel-identical; the wrap and occlusion scene is compared the same way and is within 4 channel steps on D3D12 (`d3d12-pbr-materials-channel`). The browser WebGPU Backend has no 3D image lane yet and is not covered.
