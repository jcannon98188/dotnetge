# DotNetGE.Platform.Browser.Cases.Host

A thin executable host for the browser wire-format Cases: `dotnet run --project tests/DotNetGE.Platform.Browser.Cases.Host` runs them on CoreCLR, and the cases lane of `eng/Build` also publishes it with NativeAOT and runs the result.

- Role: the CoreCLR and NativeAOT host of the `Platform.Browser.Wire` suite (ADR 0020, ADR 0027).
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Platform.Browser.Cases`, `DotNetGE.Testing.Cases`
