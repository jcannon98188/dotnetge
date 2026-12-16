# DotNetGE.DebugUi.Tests

CoreCLR-only tests that the Debug UI is a dev tool.

- Role: MSTest on Microsoft.Testing.Platform (ADR 0020, ADR 0012). The Debug UI is compiled only where `DOTNETGE_DEBUGUI` is defined, which is every configuration but Release (`DotNetGE.Sdk.props`). `ReleaseBuildTests` builds `src/DebugUi` in Release into a temporary folder and checks, from its metadata, that the assembly has no Debug UI types, and, when this project is not itself a Release build, that the build under test does have the service and the frame its panels draw into.
- What the Debug UI does is covered by the portable Cases in `DotNetGE.DebugUi.Cases`, on every host, and by the Debug UI scene of `DotNetGE.Images.Cases`, which draws it and compares the picture with a golden.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.DebugUi`, `MSTest`
