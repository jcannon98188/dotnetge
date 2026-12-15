# DotNetGE.Platform.Browser

The browser Platform Layer: C# plus the Shim, Worker Host and Command Stream executor JS.

- Layer: `src/` (runtime).
- ADRs: 0006, 0016, 0021 (see `docs/adr/`).
- Target: net11.0.
- Skeleton only: the implementation arrives with its engine-v1-build ticket. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`
