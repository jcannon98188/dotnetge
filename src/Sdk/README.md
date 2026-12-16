# DotNetGE.Sdk

The stub of the MSBuild props and targets package every Game Module and Launcher references. It has no assembly.

- Layer: `src/` (runtime), packaged as a build-assets-only NuGet package.
- ADRs: 0006, 0027, 0029, 0033 (see `docs/adr/`).
- Today it turns on the AOT and trim analyzers and the banned-API list (`build/BannedSymbols/`), and rejects an exemption that has no recorded reason (DNGE0101). Every project under `src/` imports the same files from source (`src/Directory.Build.props`).
- `DOTNETGE_RECORDER` and `DOTNETGE_DEBUGUI` are defined in every configuration but Release, so the recorder and the Debug UI are compiled out of a Release build (ADR 0012, ADR 0020).
- Later tickets add the shader and bake task wiring and the Release symbol that compiles out the particle readback hook.
- The banned-API analyzer is a package dependency here; in a packed Sdk it flows to consumers transitively.

Allowed references: `Microsoft.CodeAnalysis.BannedApiAnalyzers`
