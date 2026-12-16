# DotNetGE.Particles.Cases

The Particles suite: Emitter playback, the pool, Definitions, Emitters in a headless World, the renderer on the null Backend, and the reference simulator the GPU Cases use.

- Role: ADR 0020's naive reference models as the Oracle, on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Particles.Cases.Host` and `.Host.Wasm`).
- Covers: `PlaybackCases` (spawn counts and completion per Frame against an integer model that lists every spawn, in units of 1/64 s so every comparison is exact); `PoolCases` (first fit, refusal and the sweep against a naive model); `DefinitionCases` (the registry, validation, the baked tables against the straight-line formula); `SystemCases` (slices, the one clear, destroy on complete, a full pool, a missing Definition); `RendererCases` (the dispatch, the writes and the draws through the Command Stream the null Backend records); `SimulatorCases` (the reference simulator itself against closed forms and values worked by hand: ballistic motion, a bounce, drag, turbulence, the ring, the start ranges, the hash).
- `ReferenceSimulator` is public because `tests/DotNetGE.Images.Cases` compares the real GPU pool with it slot by slot (alive counts and completion Frames exactly, floats within `particle-slot-float`). It works in double precision; the spawn values are computed in float because the hash is.
- Tolerances: `tolerances.json`, embedded so every host reads the same values, each with its reason.
- Not covered here: the kernel and the draw shader on a GPU. `tests/DotNetGE.Images.Cases` runs them on Vulkan and Direct3D 12.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Particles`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Particles`, `DotNetGE.Platform.Headless`, `DotNetGE.Rhi`, `DotNetGE.Rhi.Null`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
