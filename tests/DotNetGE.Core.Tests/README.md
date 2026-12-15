# DotNetGE.Core.Tests

CoreCLR-only tests of Core: golden generated-source tests of the Component generator, and the generated MSTest adapter that runs the portable `DotNetGE.Core.Cases` suite under `dotnet test`.

- Role: MSTest on Microsoft.Testing.Platform (ADR 0020). The ECS behaviour itself is tested in `DotNetGE.Core.Cases`, which also runs on NativeAOT and Mono WASM.
- Ships: no, repo-only.
- Set `DOTNETGE_UPDATE_GOLDEN=1` to rewrite the golden files after an intended generator change, then review the diff.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Cases`, `DotNetGE.Core.Generators`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`, `Microsoft.CodeAnalysis.CSharp`, `MSTest`
