# DotNetGE.Rhi.WebGpu

The WebGPU Backend (browser family).

- Layer: `src/` (runtime).
- ADRs: 0006, 0008, 0021 (see `docs/adr/`).
- Target: net11.0.
- Skeleton only: the implementation arrives with its engine-v1-build ticket. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Rhi`, `DotNetGE.Rhi.CommandStream`
