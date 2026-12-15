# DotNetGE.Testing.Cases.Generators

The source generator behind the Case registry: it turns every `[Case]` method into an entry of `<AssemblyName>.GeneratedCases.All`, and, when `DotNetGECaseAdapterRegistries` is set, writes the MSTest adapter class.

- Layer: `src/` (runtime package, delivered as an analyzer beside `Testing.Cases`).
- ADRs: 0020, 0029 (see `docs/adr/`). ADR 0029 does not list this assembly; it is the generator ADR 0020 calls for, separate from `Core.Generators` because every Conformance Suite needs it and none needs the ECS generators.
- Target: netstandard2.0.
- Reference it as an analyzer: `<ProjectReference Include="..." OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`.
- Diagnostics: `DNGETC001` (a Case must be a static, parameterless, non-generic void method), `DNGETC002` (a Case must not be private or protected, nor sit in such a type), `DNGETC003` (duplicate Case name).
- Tested by golden generated-source tests in `tests/DotNetGE.Testing.Cases.Tests/Golden`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `Microsoft.CodeAnalysis.CSharp`
