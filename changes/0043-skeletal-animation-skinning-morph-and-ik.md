---
kind: spi
packages: DotNetGE.Animation, DotNetGE.Graphics, DotNetGE.Renderer3D
---
Adds skeletal animation, skinning, morph targets and inverse kinematics (ADR 0028). All of it is `[unstable]` and cosmetic: it is never replicated or predicted.

`DotNetGE.Animation` gets the `Skeleton` and `AnimationClip` Assets (baked by `SkeletonFormat` and `AnimationClipFormat`, loaded by `SkeletonLoader` and `AnimationClipLoader`), the `Animator` Component with its `AnimationSlot`s (clips blended by weight and speed, with `PoseLayer`s and subtree joint masks), the derived `SkeletonPose` cache that `Poses` reads (world and skin matrices per joint, and the `Socket`s that follow a joint), and three IK solvers in `IkSolvers` driven by `IkConstraint` Components: two-bone with a pole, CCD with joint limits, and look-at. `SkeletalAnimationSystems.Create` returns the Systems that evaluate clips, apply IK, and publish each skeleton's Skin Palette.

`DotNetGE.Graphics` gets plain data that both sides read, so Animation never references a Renderer and a Renderer never references Animation: the `SkinAsset` Asset (up to four joint influences per vertex and up to eight morph targets, baked by `SkinFormat`, loaded by `SkinLoader`, with `UsedJoints` and `MorphReach`), the `SkinnedMesh` and `MorphWeights` Components and the `SkinPalettes` table of `SkinPalette`s.

`DotNetGE.Renderer3D` draws a mesh with a `MeshDeformation` by linear-blend (palette) skinning with morph targets, in the lit and the shadow pass: skinned shaders are optional extra modules of the `MeshRenderer` constructor (`PbrShader.SkinnedModule`, `ShadowShader.SkinnedModule`), and without them a deformed mesh is drawn in its bind pose. Culling, blended-draw order and the shadow map fit use `MeshBatcher.LocalBounds`, a box sure to hold the deformed mesh.
