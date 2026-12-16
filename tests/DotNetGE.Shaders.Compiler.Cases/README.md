# DotNetGE.Shaders.Compiler.Cases

The Shader Compiler suite: the WGSL front-end Cases and the corpus gate, run on CoreCLR only (hosted by `DotNetGE.Shaders.Compiler.Cases.Host`).

- Role: ADR 0020's oracle-first testing of the WGSL compiler (ADR 0009). The compiler is build and dev tooling, so there is no NativeAOT or Mono WASM host and the suite's entry in `eng/case-counts.json` (`ShadersCompiler`) has no `wasmHost`.
- Rule Cases (`SyntaxCases`, `TypeCases`, `BuiltinCases`, `ConstantEvaluationCases`, `StatementCases`, `EntryPointCases`, `LayoutCases`, `AttributeCases`, `ExtensionCases`, `DiagnosticCases`) compile small programs through `WgslCompiler.Compile` and assert the verdict and the stable diagnostic name. Expected verdicts are what Tint answers for the same program, not what the implementation happens to do.
- `CorpusAgreementCases` is the gate: the compiler's accept and reject verdict must equal Tint's recorded verdict on every program of the project's own corpus and the WebGPU CTS sample under `tests/corpus/wgsl`, except the programs listed in `divergences.txt`, which must stay exact. naga's recorded verdicts and the CTS expectations are compared and reported, not gated. It also requires every rejection to carry a named error from the diagnostics registry. See `tests/corpus/wgsl/README.md`.
- SPIR-V Cases (`SpirvEntryPointCases`, `SpirvResourceCases`, `SpirvControlFlowCases`, `SpirvBuiltinCases`, `SpirvDiagnosticCases`, `SpirvCorpusCases`) emit modules through `SpirvBackend` and validate them with `spirv-val` (found through `SPIRV_VAL`, `VULKAN_SDK` or `PATH`): a missing validator skips the Case locally and fails it in CI (ADR 0020). `SpirvCorpusCases` runs every accepted program of the corpus through the backend and the validator. `ShaderReflectionCases` covers reflection, the Variant module set and `WGSL6014`/`WGSL6015`.
- The Cases read the recorded verdicts and the corpus from the repository, found from `DotNetGE.slnx`; they need no live Oracle.
- CI expects exactly the Case count in `eng/case-counts.json`; changing the suite means changing that file.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Rhi`, `DotNetGE.Shaders.Compiler`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
