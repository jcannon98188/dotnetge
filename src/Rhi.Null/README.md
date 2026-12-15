# DotNetGE.Rhi.Null

The Null Backend: records the Command Streams it accepts.

- Layer: `src/` (runtime).
- ADRs: 0008, 0020 (see `docs/adr/`).
- Target: net11.0.
- Contents: `NullBackend`, which accepts every call, draws nothing and records each Frame's Command Stream as a `RecordedFrame` that tests decode and assert on; `NullBackendOptions` can delay pipeline readiness to exercise asynchronous pipeline creation.
- Fake adapter profile (ADR 0022): `NullBackend` is also an `IAdapterSource`. By default it lists one integrated adapter that has every V1 Feature; `NullBackendOptions.Adapters` and `GraphicsApiAvailable` script any machine (discrete and software adapters, missing Features, low Limits, no GPU API), so every Reason Code and the whole Requirement merge are tested headlessly. The assembly publishes `[assembly: BackendFeatures]` with the 11 V1 Features, not the reserved ASTC and ETC2.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Rhi`, `DotNetGE.Rhi.CommandStream`
