# DotNetGE.Net.Cases.Host

A thin executable that runs the Net Cases through `CaseHost`: `dotnet run` on CoreCLR, and published with NativeAOT by the `cases` lane of `eng/Build`.

- Role: the CoreCLR and NativeAOT hosts of ADR 0020 and ADR 0027 for the replication suite.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Net.Cases`, `DotNetGE.Testing.Cases`
