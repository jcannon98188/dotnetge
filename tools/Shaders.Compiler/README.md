# DotNetGE.Shaders.Compiler

The managed WGSL Shader Compiler, a library the dev launcher runs in-process.

- Layer: `tools/` (build-time only).
- ADRs: 0009 (see `docs/adr/`).
- Target: net11.0.
- Pipeline: `WgslCompiler.Compile(source)` lexes, parses, checks (types, constant evaluation, entry points, layout) and lowers WGSL to a typed IR (`CompileResult`), reporting rejections as `ShaderDiagnostic`s with stable codes and names from the `Diagnostics` registry. CoreCLR only: it is build and dev tooling and never links into a shipped Game.
- Verified by `tests/DotNetGE.Shaders.Compiler.Cases` (unit Cases per rule, plus agreement with Tint over `tests/corpus/wgsl`). Known gaps are the uniformity analysis, Tint's experimental `buffer<N>` type, and the constant evaluation of some less common builtins.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
