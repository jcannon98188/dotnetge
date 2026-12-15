# DotNetGE.Shaders.Compiler.Cases.Host

A thin executable that runs the Shader Compiler Cases through `CaseHost`: `dotnet run` on CoreCLR.

- Role: the CoreCLR host of ADR 0020 and ADR 0027 for the Shader Compiler suite. There is no NativeAOT or Mono WASM host: the compiler is build and dev tooling (ADR 0009) and the suite is CoreCLR-only, so its entry in `eng/case-counts.json` has no `wasmHost` and the `cases` lane runs it on CoreCLR alone.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Shaders.Compiler.Cases`, `DotNetGE.Testing.Cases`
