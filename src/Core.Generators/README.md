# DotNetGE.Core.Generators

Source generators for Core: Components and Systems today; Services and input Actions arrive with their tickets.

- Layer: `src/` (runtime package, delivered as an analyzer beside `Core`).
- ADRs: 0002, 0003, 0031 (see `docs/adr/`).
- Target: netstandard2.0.
- Reference it as an analyzer: `<ProjectReference Include="..." OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`.
- `ComponentGenerator`: every `[Component]` struct becomes an `IComponent` with a generated `ComponentDescriptor` (name, 64-bit stable id, size, Tag flag), and `<AssemblyName>.GeneratedComponents.All` lists the assembly's descriptors sorted by name. A struct with no instance fields is a Tag (size 0).
- The descriptor also lists the Component's settable fields (`ComponentField`: dotted name, offset measured on a real value, size, kind; a nested struct's fields are flattened, `Entity`, `TextHandle` and `AssetRef<T>` have their own kinds) and whether the struct is `[Replicated]`, which is what the Scene bake (ADR 0023) reads. `ComponentDescriptor.LayoutHash` hashes that layout, so a baked Scene detects a Component that changed after it was baked.
- Diagnostics: `DNGECO001` (the struct and its containing types must be `partial`, and not a ref struct), `DNGECO002` (not unmanaged), `DNGECO003` (generic), `DNGECO004` (private or protected, or inside such a type), `DNGECO005` (two Components hash to the same stable id).
- `SystemGenerator`: every `[System(Phase)]` static method becomes a `SystemDescriptor` (declared reads and writes taken from its `ref`/`in` Component parameters, the `[With<T>]`/`[Without<T>]` filters, `Entity`, `CommandBuffer` and an Exclusive `World` parameter) plus a generated loop over matching archetypes and chunks. `<AssemblyName>.GeneratedSystems.All` lists the assembly's descriptors sorted by full name, which is their registration order.
- System diagnostics: `DNGECO010` (not a public or internal static void non-generic method), `DNGECO011` (unsupported parameter), `DNGECO012` (a Component declared twice), `DNGECO013` (contradicting `With`/`Without`), `DNGECO014` (an Exclusive System with a Query or filter), `DNGECO015` (data access to a Tag), `DNGECO016` (an ordering constraint names nothing, a warning because the target may live in another assembly), `DNGECO017` (an ordering cycle), `DNGECO018` (a constraint that reaches only other Phases), `DNGECO019` (two Systems with one full name).
- `AssetCatalogGenerator`: turns the content folder into typed Asset references (ADR 0017). Its inputs are AdditionalFiles: every file of the content folder (the MSBuild property `DotNetGEContentRoot` names the folder, and paths are taken relative to it) and one or more `.assetmap` files whose lines (`.png = Game.Texture`, with `//` comments) say which runtime type each file extension loads as. It emits `<RootNamespace>.AssetCatalog` with one `AssetRef<T>` per mapped file (`textures/ground-tile.png` is `TexturesGroundTile`) and `<RootNamespace>.AssetSets` with one `AssetSetRef` per `.set` file, so a wrong Asset type is a compile error. The ids are computed from `src/Core/Assets/AssetIdentity.cs`, compiled into this project as well, so the generator, the baker and the runtime agree.
- Asset catalog diagnostics: `DNGEAS001` (a path a platform cannot store), `DNGEAS002` (two paths differ only in case), `DNGEAS003` (two paths make the same catalog name), `DNGEAS004` (a malformed or repeated line of an `.assetmap`).
- Tested by golden generated-source tests in `tests/DotNetGE.Core.Tests/Golden` and, for the Asset catalog, `tests/DotNetGE.Content.Tests/Golden`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `Microsoft.CodeAnalysis.CSharp`
