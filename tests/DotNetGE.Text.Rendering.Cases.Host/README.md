# DotNetGE.Text.Rendering.Cases.Host

A thin executable that runs the text rendering Cases through `CaseHost`: `dotnet run` on CoreCLR, and published with NativeAOT by the `cases` lane of `eng/Build`. Its `record-freetype [--check]` command records, or drift-checks, the FreeType Oracle output the rasteriser Cases compare with.

- Role: the CoreCLR and NativeAOT hosts of ADR 0020 and ADR 0027 for the text rendering suite.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Text.Rendering.Cases`, `DotNetGE.Testing.Cases`
