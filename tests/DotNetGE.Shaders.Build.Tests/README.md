# DotNetGE.Shaders.Build.Tests

CoreCLR-only MSTest tests of the Shader reflection generator (ADR 0009, ADR 0022, ADR 0020).

- Golden generated-source tests: the reflection of a Shader built by the Shader Compiler becomes `<Name>Shader` source. Rerun with `DOTNETGE_UPDATE_GOLDEN=1` to rewrite `Golden/` and review the diff.
- Generated layouts against the reflection: the generated source is compiled and loaded, and its bind group layouts, vertex layout, structure constants and entry points are compared with the `ShaderReflection` and with hand-written expectations.
- The Variant selector against its definition (the first Variant whose Features are all present) for every combination of the relevant Features.
- The build-time check: the generated `[assembly: RequireFeature]` attributes make the Launcher generator report `DNGELG001` for a required Feature no linked Backend publishes.
- Bad input: invalid or foreign-version reflection (`DNGESG001`), an unknown Feature (`DNGESG002`), a compilation without the RHI.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Launcher.Generators`, `DotNetGE.Rhi`, `DotNetGE.Shaders.Build`, `DotNetGE.Shaders.Compiler`, `Microsoft.CodeAnalysis.CSharp`, `MSTest`
