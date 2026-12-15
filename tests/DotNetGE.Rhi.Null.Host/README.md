# DotNetGE.Rhi.Null.Host

A thin executable that runs the RHI Conformance Suite against the null Backend through `RhiConformance.Run`: `dotnet run` on CoreCLR, and published with NativeAOT by the `cases` lane of `eng/Build`. It advertises the capability tags the null Backend earns (`rhi.api-semantics`), so only the API-semantics subset runs.

- Role: the CoreCLR and NativeAOT hosts of the null Backend's conformance run (ADR 0020, ADR 0027).
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Rhi`, `DotNetGE.Rhi.Null`
