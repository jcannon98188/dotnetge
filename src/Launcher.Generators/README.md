# DotNetGE.Launcher.Generators

The Requirements generator every Game Module and Launcher references.

- Layer: `src/` (runtime).
- ADRs: 0022, 0023, 0029 (see `docs/adr/`).
- Target: netstandard2.0.
- `RequirementsGenerator` merges every `[assembly: RequireFeature]` and `[assembly: RequireLimit]` the Launcher's own assembly and every assembly it references declare: required wins over optional, the largest value of each Limit (the smallest for the two alignment limits). The Launcher's `TextureCompression` property (`BC` by default, `ASTC`, `ETC2` or `None`, ADR 0023) adds the matching required Feature.
- It checks the required Features against every linked Backend's `[assembly: BackendFeatures]` and emits `DotNetGE.Launcher.GeneratedRequirements` (`Merged`, a `RequirementSet`, and `BootManifestJson`, the Boot Manifest the browser Worker Host reads). Limits are checked only at start-up. Nothing is generated when the compilation does not reference the Rhi.
- It matches the Rhi attributes by metadata name and reads Feature and Limit names from the attribute's enum, so it does not reference the Rhi. Its table of kebab-case Feature names mirrors `FeatureNames`; a test in `tests/DotNetGE.Launcher.Generators.Tests` keeps them in step.
- Diagnostics: `DNGELG001` (error) a required Feature is not published by a linked Backend, naming the Feature, the declaring assembly and the Backend; `DNGELG002` (error) an unknown `TextureCompression` value.
- Not done yet: a Shader's `#require` joining the required set, and closure over Feature dependencies (no V1 Feature depends on another). The Boot Manifest file itself is written by the publish targets of `DotNetGE.Platform.Browser` (`dotnetge.boot-manifest.json` in `wwwroot`).
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `Microsoft.CodeAnalysis.CSharp`
