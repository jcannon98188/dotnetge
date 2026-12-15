# DotNetGE.Text.Shaping.Cases.Host

A thin executable that runs the Latin shaping Cases through `CaseHost`: `dotnet run` on CoreCLR, and published with NativeAOT by the `cases` lane of `eng/Build`.

- Role: the CoreCLR and NativeAOT hosts of ADR 0020 and ADR 0027 for the shaping suite.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Text.Shaping.Cases`, `DotNetGE.Testing.Cases`
