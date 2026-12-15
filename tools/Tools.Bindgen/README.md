# DotNetGE.Tools.Bindgen

Generates the committed SDL3, Vulkan and D3D12 bindings.

- Layer: `tools/` (build-time only).
- ADRs: 0007, 0029 (see `docs/adr/`).
- Target: net11.0.
- Skeleton only: the implementation arrives with its engine-v1-build ticket. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
