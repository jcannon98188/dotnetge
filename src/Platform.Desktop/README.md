# DotNetGE.Platform.Desktop

The desktop Platform Layer over SDL3, and its audio Sink.

- Layer: `src/` (runtime).
- ADRs: 0007, 0016 (see `docs/adr/`).
- Target: net11.0.
- Skeleton only: the implementation arrives with its engine-v1-build ticket. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Bindings.Sdl3`
