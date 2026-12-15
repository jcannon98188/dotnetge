# DotNetGE.Scenes.Cases

The Scene suite: the Scene text, the bake after the C# compile, spawning through the Command Buffer, nested Scene overrides and the server-only Network Id hook, tested through public API only.

- Role: ADR 0023's Scene seam. A Scene is written as text or built in C#, baked against the compiled Components (the generated descriptors with their field metadata), loaded as a Scene Asset and spawned in a headless `Game` or a bare `World`. Runs on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Scenes.Cases.Host` and `.Host.Wasm`).
- Covers: that a Scene spawns the expected Entities and Components, nested overrides (outer wins, spawn overrides last), the named diagnostic of a bake that names a missing Component type or field, byte-identical re-bakes, the layout check of a stale bake, Entity, text and Asset Reference fields, the destroy cascade of a Scene instance, pending spawns of Assets that are still loading, and Network Ids on a Server only.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Scenes`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Platform.Headless`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
