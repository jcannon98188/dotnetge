# DotNetGE.Content.Build

The baker: turns content sources into the Content Packs and manifest the runtime loads. The MSBuild task and the plugin host that wrap it arrive with their own tickets.

- Layer: `tools/` (build-time only).
- ADRs: 0017, 0023 (see `docs/adr/`).
- Target: netstandard2.0.
- Implemented (engine-v1-build/11): `ContentBaker.Bake` takes a `BakeRequest` (the Target Profile, the sources with their data and reference dependencies, the Asset Sets, the importers) and returns a `BakeResult`: the manifest and the Content Packs by name, with `WriteTo` to put them in a directory. It is deterministic: the same inputs give the same bytes whatever the order they are listed in. The build id covers the engine version, the importers and the content but not the Target Profile, so every profile's output of one build carries one id. The boot Set is laid out first, then each Set in its own pack (split at `MaxPackBytes`). Problems are `BakeException` diagnostics `DNGEBK001` to `DNGEBK010`: a case collision, an invalid path, no importer, a missing dependency, an empty Set, an id collision, an undeclared boot Set, a failing importer, a duplicate importer, a cycle of data dependencies.
- Not yet: the bake cache, the loose development cache and compression codecs (only the stored form exists).
- `src/Core/Assets/AssetIdentity.cs` and `ContentPackFormat.cs` are compiled into this project from the runtime's own source.
- Tests: `tests/DotNetGE.Content.Cases`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
