# DotNetGE.Core.Generators

Source generators for Core: Components today; Systems, Services and input Actions arrive with their tickets.

- Layer: `src/` (runtime package, delivered as an analyzer beside `Core`).
- ADRs: 0002, 0003, 0031 (see `docs/adr/`).
- Target: netstandard2.0.
- Reference it as an analyzer: `<ProjectReference Include="..." OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`.
- `ComponentGenerator`: every `[Component]` struct becomes an `IComponent` with a generated `ComponentDescriptor` (name, 64-bit stable id, size, Tag flag), and `<AssemblyName>.GeneratedComponents.All` lists the assembly's descriptors sorted by name. A struct with no instance fields is a Tag (size 0).
- Diagnostics: `DNGECO001` (the struct and its containing types must be `partial`, and not a ref struct), `DNGECO002` (not unmanaged), `DNGECO003` (generic), `DNGECO004` (private or protected, or inside such a type), `DNGECO005` (two Components hash to the same stable id).
- Tested by golden generated-source tests in `tests/DotNetGE.Core.Tests/Golden`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `Microsoft.CodeAnalysis.CSharp`
