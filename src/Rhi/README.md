# DotNetGE.Rhi

The Rendering Hardware Interface API and the unstable Backend SPI.

- Layer: `src/` (runtime).
- ADRs: 0008 (see `docs/adr/`).
- Target: net11.0.
- Contents: the WebGPU-shaped API (`Device`, `Queue`, single-use `CommandEncoder` with render and compute pass encoders), 64-bit generational handles with deferred destruction, the Baseline `Limits`, the managed validation layer with its named `ValidationError`s, and the Backend SPI (`IBackend`, `IBackendEncoder`).
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
