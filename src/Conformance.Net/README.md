# DotNetGE.Conformance.Net

The Transport SPI Conformance Suite.

- Layer: `src/` (runtime).
- ADRs: 0005, 0020, 0030 (see `docs/adr/`).
- Target: net11.0.
- Skeleton only: the implementation arrives with its engine-v1-build ticket. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Net`, `DotNetGE.Testing.Cases`
