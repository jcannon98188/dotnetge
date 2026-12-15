# DotNetGE.Rhi

The Rendering Hardware Interface API and the unstable Backend SPI.

- Layer: `src/` (runtime).
- ADRs: 0008, 0022, 0033 (see `docs/adr/`).
- Target: net11.0.
- Contents: the WebGPU-shaped API (`Device`, `Queue`, single-use `CommandEncoder` with render and compute pass encoders), 64-bit generational handles with deferred destruction, the Baseline `Limits`, the managed validation layer with its named `ValidationError`s, and the Backend SPI (`IBackend`, `IBackendEncoder`).
- Requirements (ADR 0022): the closed, append-only `Feature` enum (the 11 V1 Features plus the reserved `TextureCompressionAstc` and `TextureCompressionEtc2`) and the 35-value `Limit` enum, their names (`FeatureNames`, `LimitNames`), the assembly attributes `RequireFeature`, `RequireLimit` and `BackendFeatures`, the merged `RequirementSet` and the Device's `FeatureSet`. `Limits` carries all 35 Baseline values. The unstable `IAdapterSource` (with `AdapterInfo` and `AdapterKind`) is how a Backend lists its adapters for the start-up check in `DotNetGE.Graphics`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
