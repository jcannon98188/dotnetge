# DotNetGE.Renderer3D.Cases.Host

A thin executable that runs the 3D Renderer Cases through `CaseHost`: `dotnet run` on CoreCLR, and published with NativeAOT by the `cases` lane of `eng/Build`.

- Role: the CoreCLR and NativeAOT hosts of ADR 0020 and ADR 0027 for the 3D Renderer suite.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Renderer3D.Cases`, `DotNetGE.Testing.Cases`
