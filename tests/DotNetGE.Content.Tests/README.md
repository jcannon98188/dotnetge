# DotNetGE.Content.Tests

CoreCLR-only MSTest tests of the content pipeline that cannot run on every host.

- Role: golden generated-source tests of the Asset catalog generator (`DotNetGE.Core.Generators`), compile-error checks that a wrongly typed `AssetRef<T>` does not build, Unicode NFC normalisation of Asset paths, and the headless `DirectoryContentArea` against real files, including a bake to a directory and a load back. The portable bake and loader behaviour lives in `DotNetGE.Content.Cases`.
- Golden files are in `Golden/`; rerun with `DOTNETGE_UPDATE_GOLDEN=1` to rewrite them and review the diff.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Platform.Headless`, `MSTest`, `Microsoft.CodeAnalysis.CSharp`
