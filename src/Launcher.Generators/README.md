# DotNetGE.Launcher.Generators

The Requirements generator every Game Module and Launcher references.

- Layer: `src/` (runtime).
- ADRs: 0022, 0029 (see `docs/adr/`).
- Target: netstandard2.0.
- Skeleton only: the implementation arrives with its engine-v1-build ticket. Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
