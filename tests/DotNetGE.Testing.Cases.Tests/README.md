# DotNetGE.Testing.Cases.Tests

Tests of the Case model itself: the runner and NDJSON, the host flags, the assertion API and golden generated-source tests of the registry generator. It also hosts the generated MSTest adapter that runs the Smoke Cases on CoreCLR.

- Role: CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0020).
- Ships: no, repo-only.
- Set `DOTNETGE_UPDATE_GOLDEN=1` to rewrite the golden files after an intended generator change, then review the diff.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`, `DotNetGE.Testing.Cases.Smoke`, `Microsoft.CodeAnalysis.CSharp`, `MSTest`
