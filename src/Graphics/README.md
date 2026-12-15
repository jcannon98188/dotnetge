# DotNetGE.Graphics

The shared rendering foundation used by the 2D and 3D Renderers.

- Layer: `src/` (runtime).
- ADRs: 0010, 0022 (see `docs/adr/`).
- Target: net11.0.
- Implemented (engine-v1-build/16): `StartupCheck.Select`, the start-up check of ADR 0022. It takes the Launcher's merged `RequirementSet`, a Backend's `IAdapterSource` and `StartupOptions` (power preference, dev adapter override), drops every adapter that fails a Requirement, ranks the rest (discrete, integrated, then software with a dev-only warning) and returns the chosen adapter with the Feature Set and Limits to create the Device with (the required Features plus the optional ones the adapter has, and exactly the larger of each declared Limit and the Baseline). When nothing fits it throws a `StartupFailedException` with the right Reason Code. Unstable API (ADR 0030). The rest of the Graphics Service is not here yet.
- Tests: `tests/DotNetGE.Graphics.Cases` (CoreCLR, NativeAOT and Mono WASM) drives it with fake adapters on the null Backend.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Rhi`
