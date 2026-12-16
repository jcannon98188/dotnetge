# DotNetGE.Graphics

The shared rendering foundation used by the 2D and 3D Renderers.

- Layer: `src/` (runtime).
- ADRs: 0010, 0022 (see `docs/adr/`).
- Target: net11.0.
- Implemented (engine-v1-build/16): `StartupCheck.Select`, the start-up check of ADR 0022. It takes the Launcher's merged `RequirementSet`, a Backend's `IAdapterSource` and `StartupOptions` (power preference, dev adapter override), drops every adapter that fails a Requirement, ranks the rest (discrete, integrated, then software with a dev-only warning) and returns the chosen adapter with the Feature Set and Limits to create the Device with (the required Features plus the optional ones the adapter has, and exactly the larger of each declared Limit and the Baseline). When nothing fits it throws a `StartupFailedException` with the right Reason Code. Unstable API (ADR 0030). The rest of the Graphics Service is not here yet.
- Implemented (engine-v1-build/21): the `Camera` Component and `CameraMath` (view, projection, viewport and the world-to-screen maps of ADR 0011), the `Sprite` Component (ADR 0028), and the sprite asset kinds of ADR 0023: `SpriteAtlasLoader` (kind `atlas`: baked pages uploaded as sRGB or linear textures with all their mips and a smooth or pixel sampler) and `SpriteLoader` (kind `sprite`, one atlas dependency). Block-compressed pages are not uploadable yet (the RHI has no BC formats): the loader fails with a message naming the format, so build atlases with `TextureCompression.None` until it does.
- Implemented (engine-v1-build/52): the Shader as an Asset. `ShaderAssetFormat` is the baked bytes of a Shader (its compiled Variants, each with its Features and SPIR-V module), `ShaderAsset` the decoded Shader (`Select` picks the first Variant whose Features are all available) and `ShaderAssetLoader` the Asset Service loader of kind `shader`, with optional callbacks for creating and destroying Shader Modules. The dev launcher bakes with the Shader Compiler and reloads a Shader behind its `AssetRef<ShaderAsset>` when the source changes. Unstable API (ADR 0030).
- Tests: `tests/DotNetGE.Graphics.Cases` (CoreCLR, NativeAOT and Mono WASM) drives the start-up check and the Shader loader with fake adapters on the null Backend, and the sprite asset loaders with real baked atlases.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Rhi`
