# DotNetGE.Shaders.Build

The Shader reflection source generator (the shader MSBuild task is still to come).

- Layer: `tools/` (build-time only).
- ADRs: 0009 and 0022 (see `docs/adr/`).
- Target: netstandard2.0, a Roslyn component (ADR 0029), referenced by a project as an analyzer.
- `ShaderLayoutGenerator` reads every `*.shader.json` additional file, the `ShaderReflection.ToJson()` the Shader Compiler writes, and emits one `<Name>Shader` class per Shader: the `BindGroupLayoutDescriptor`s by group number, a `VertexBufferLayout` per vertex entry point (one tightly packed interleaved buffer), constants for the size, alignment and member offsets of each host-shareable structure, the entry point names and workgroup sizes, the `Variant` enum with the pure selector `Select(FeatureSet)` (the first Variant, most capable first, whose Features are all present), `SpirvResourceName` and `LoadSpirv` for the embedded `<Name>.<Variant>.spv` resources, and an `[assembly: RequireFeature]` for every required and optional Feature, so the Launcher generator's `DNGELG001` checks the required ones against the linked Backends.
- The namespace comes from the `Namespace` metadata of the additional file, else `RootNamespace`. Nothing is generated when the compilation does not reference the RHI. The generator does not reference the RHI or the compiler: it reads the `Feature` enum from the compilation and the reflection through its own small JSON reader.
- Diagnostics: `DNGESG001` the reflection file cannot be read (not JSON or another version), `DNGESG002` the Shader names a Feature the RHI does not have.
- Not done: the MSBuild task that runs the compiler over the Shader sources, writes the `*.shader.json` files and embeds the SPIR-V modules as the `<Name>.<Variant>.spv` resources. The engine's own shaders do not wait for it: `tools/Tools.EngineShaders` compiles them at build time into the data of `DotNetGE.EngineShaders` (engine-v1-build/56).
- Verified by `tests/DotNetGE.Shaders.Build.Tests`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `Microsoft.CodeAnalysis.CSharp`
