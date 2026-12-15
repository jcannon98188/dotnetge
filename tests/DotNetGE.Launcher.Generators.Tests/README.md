# DotNetGE.Launcher.Generators.Tests

CoreCLR-only MSTest tests of the Requirements generator (ADR 0022, ADR 0020).

- Golden generated-source tests: the merged Requirements a Launcher links become `GeneratedRequirements.Merged` and the Boot Manifest JSON. Rerun with `DOTNETGE_UPDATE_GOLDEN=1` to rewrite `Golden/` and review the diff.
- The build-time Feature check: a fake Backend assembly (built in the test from source, carrying `[assembly: BackendFeatures(...)]`) that cannot advertise a required Feature fails the build with `DNGELG001`, naming the Feature, the declaring assembly and the Backend.
- The merge rules: required wins over optional, the largest value of each Limit (the smallest for the two alignment limits), closure over Feature dependencies, and the Launcher's `TextureCompression` setting adding the required texture Feature (BC by default, ASTC for a fake mobile adapter with no BC).
- The start-up half of ADR 0022 (Reason Codes, adapter choice) is tested by Cases in `tests/DotNetGE.Graphics.Cases`.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Launcher.Generators`, `DotNetGE.Rhi`, `DotNetGE.Rhi.Null`, `Microsoft.CodeAnalysis.CSharp`, `MSTest`
