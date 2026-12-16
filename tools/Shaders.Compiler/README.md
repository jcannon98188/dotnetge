# DotNetGE.Shaders.Compiler

The managed WGSL Shader Compiler, a library the dev launcher runs in-process.

- Layer: `tools/` (build-time only).
- ADRs: 0009 (see `docs/adr/`).
- Target: net11.0.
- Pipeline: `WgslCompiler.Compile(source)` lexes, parses, checks (types, constant evaluation, entry points, layout) and lowers WGSL to a typed IR (`CompileResult`), reporting rejections as `ShaderDiagnostic`s with stable codes and names from the `Diagnostics` registry. CoreCLR only: it is build and dev tooling and never links into a shipped Game.
- Build layer: `ShaderBuilder.Build` runs the preprocessor (`#import`, `#require`, `#optional <feature> as <TOGGLE>`, `#variant`, `#if`), compiles each Variant and, unless `ShaderBuildOptions.EmitSpirv` is false, lowers it with `SpirvBackend.Emit` to a SPIR-V module (1.3 by default; 1.4 and 1.5 selectable). `ShaderReflection` (`ShaderBuildResult.Reflection`) reports bind groups, vertex inputs, fragment outputs, entry points and structure layouts, and `ToJson()` is what `DotNetGE.Shaders.Build` generates from.
- SPIR-V backend: logical addressing, GLSL450 memory model, structured control flow, one module per Variant. Constructs it does not lower are `WGSL7xxx` errors: `f16`, subgroup and quad operations, 2-component atomics and `atomicStoreMax`/`atomicStoreMin`, `pack4xI8`/`pack4xU8` and the `dot4*Packed` builtins, `texture_external`, `textureSampleBaseClampToEdge`, `bgra8unorm` and other unsupported storage formats, override-sized workgroup sizes and array counts, and some `arrayLength` forms. `discard` lowers to `OpKill` (terminating, not demote); pointer parameters are passed by copy-in and copy-out; uniform buffers use the scalar-aligned (std430-style) layout and need `--uniform-buffer-standard-layout` to validate; runtime-array indices are not clamped and rely on robust buffer access.
- Verified by `tests/DotNetGE.Shaders.Compiler.Cases` (unit Cases per rule, agreement with Tint over `tests/corpus/wgsl`, SPIR-V Cases, and every emitted module through `spirv-val`). Known gaps are the uniformity analysis, Tint's experimental `buffer<N>` type, and the constant evaluation of some less common builtins.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
