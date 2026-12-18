---
kind: spi
packages: DotNetGE.Renderer3D
---
A Material in alpha mask mode now casts a shadow with the cut-out shape of its surface (ADR 0038). `MeshRenderer`'s shadow pass draws such a submesh with a masked pipeline whose fragment stage samples the Material's base colour and discards below the cutoff, as the lit shader does; every other Material keeps the depth-only pipeline with no fragment stage and no lookup, and the masked pipelines are made on first use. `ShadowShader` gained `MaskedVertexEntry` and `MaskedFragmentEntry`, and `ShadowShader.Wgsl` and `ShadowShader.SkinnedWgsl` gained those entry points and the Material's bindings (bind group 1, or 2 for the skinned variant), so a game that took the shadow shaders as source takes the new text. Images of scenes with an alpha-masked, shadow-casting mesh change: the shadow was a whole quad.
