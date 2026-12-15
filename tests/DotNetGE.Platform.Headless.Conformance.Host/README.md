# DotNetGE.Platform.Headless.Conformance.Host

A thin executable that runs the Platform Layer Conformance Suite against the managed headless layer through `PlatformConformance.Run`: `dotnet run` on CoreCLR, and published with NativeAOT by the `cases` lane of `eng/Build`. The headless layer advertises every capability tag (core, Storage, Storage faults), so the whole suite runs.

- Role: the CoreCLR and NativeAOT hosts of the headless layer's conformance run (ADR 0020, ADR 0027); the headless layer must pass the suite it ships beside.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Platform`, `DotNetGE.Platform.Headless`
