# An alpha-masked material casts a cut-out shadow through a fragment stage that samples the material, and an opaque one keeps the depth-only pipeline

The shadow pass chooses its pipeline per submesh by two facts: whether the mesh is deformed (ADR 0028) and whether its Material is in alpha mask mode. An opaque or blending Material is drawn by the depth-only pipeline of ADR 0035, which has no fragment stage and samples nothing. A Material in alpha mask mode is drawn by a masked pipeline of the same shader module: its vertex entry point `vs_masked` also reads the uv (vertex attribute 1, beside the position at 0) and passes it on, and its fragment entry point `fs_masked` writes no colour, samples the Material's base-colour texture, computes the alpha the lit shader computes (the base-colour factor's alpha times the texture's alpha when the Material has a base-colour texture) and discards a fragment below the Material's cutoff. The depth the pass writes is therefore the depth of the cut-out surface, and the lit shader's lookup sees the same shape the surface has. The masked pipeline keeps the depth bias, the Depth32Float target and the no-cull state of the opaque one.

The masked pipeline binds the Material at the group after the light's (plain) or after the skin's (skinned): group 1, or group 2 for a skinned mesh. It uses the same bind group the lit pass makes for that Material, so the shadow pass builds no uniform of its own, and the same pipeline layout object as the lit pass's Material layout, so the shader declares only the three bindings it reads (the uniform, the base-colour texture and the sampler) and the layout may hold the other texture bindings. The Material is the one the draw uses, the candidate's override if it has one, so an override decides whether a mesh is masked. A mesh whose submeshes differ draws each by its own Material.

The masked pipelines and their layouts are made on first use, as the double-sided and skinned variants already are: a frame with no masked caster makes none, and a scene with only opaque casters pays nothing.

We put the masked entry points in the existing shadow modules, not in modules of their own, so a Game that takes the shader as source or compiled from its build takes one module and the `EngineShader` enum and the `ShadowShader` constructors do not change; a Backend takes the entry point by name from the pipeline descriptor. We kept the opaque pipeline apart from the masked one, not one pipeline that always samples, because the opaque one is the common case and a texture lookup for every shadow fragment of a scene of opaque meshes is a cost with nothing to show for it.

## Considered Options

- **One shadow pipeline that always samples and discards**: no variants, but every opaque caster pays for a lookup and a branch, and a mesh with no uv would need a dummy attribute.
- **Sort masked casters into a separate pass**: no per-draw pipeline switch inside the loop, but two passes into one depth texture with a load operation to keep the first, which is more state for the same result; the switch is cheap and rare.
- **Alpha-to-coverage**: a soft edge and no discard, but a shadow map has one sample per texel and no coverage mask to write, and it would change the shape from the surface's.
- **Separate masked shader modules and an enum value each**: isolates the new code, but changes the public constructors and the generated shader table for no gain.
- **A separate Material bind group for the shadow pass**: lets the shadow shader own its layout, but builds and uploads a second uniform per Material per frame for data the lit pass already uploaded.

## Consequences

- ADR 0010 and ADR 0035 are amended: a shadow caster has no fragment stage only when its Material is not alpha masked. `ShadowShader.Wgsl` and `ShadowShader.SkinnedWgsl` gained the masked entry points and the Material's bindings, and `ShadowShader` gained `MaskedVertexEntry` and `MaskedFragmentEntry`; a Game that took the shadow shaders as source takes the new text.
- A masked caster needs a uv: the mesh format has one in every vertex, so any mesh can be drawn this way, and a Material with no base-colour texture is masked by its factor's alpha alone, which makes every fragment of the surface in or out together.
- The shadow pass sets the Material's bind group per masked draw in the order the draws are sorted, which groups by mesh, so a mesh with one Material sets it once. A scene of masked casters alternating with opaque ones switches pipelines at each change.
- A masked caster in the browser Backend is not verified for the same reason as every shadow-casting scene there (ADR 0035): the executor maps a `SampledTexture` binding to the sample type `float`, which the depth texture the lit pass reads does not satisfy. The new module is plain WGSL and the browser lane compiles it.
- Instancing keeps working with the masked pipelines: the instance index is the object index in both entry points, as in the opaque one.
- A blending Material still casts an opaque shadow, as before: a half-transparent surface has no single right shadow, and a stochastic or filtered one is a different change.
