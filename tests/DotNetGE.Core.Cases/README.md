# DotNetGE.Core.Cases

The portable ECS suite: Components, the World, Entity handles and Command Buffers, tested through the public API only.

- Role: ADR 0020's "stateful cores are tested against naive reference models with random operation sequences", run on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Core.Cases.Host` and `.Host.Wasm`) and, on CoreCLR, under MSTest through the generated adapter in `DotNetGE.Core.Tests`.
- `ReferenceModel` is the deliberately naive, test-only model (a dictionary of entity to component values). `RandomOperations` drives the ECS and the model with the same seeded operation sequence and compares their whole state after every step. A failure names the seed and the step; add the seed to `RandomOperationCases.RegressionSeeds` to keep it as a permanent case.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Core`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
