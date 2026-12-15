# DotNetGE.Content.Build

The bake and pack MSBuild task and the plugin host.

- Layer: `tools/` (build-time only).
- ADRs: 0017, 0023 (see `docs/adr/`).
- Target: netstandard2.0.
- Skeleton only: the implementation arrives with its engine-v1-build ticket. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
