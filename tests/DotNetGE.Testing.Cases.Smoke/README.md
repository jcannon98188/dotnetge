# DotNetGE.Testing.Cases.Smoke

The portable smoke suite: a handful of Cases that prove the Case model runs on CoreCLR, a NativeAOT executable and Mono WASM.

- Role: the AOT and WASM proof of ADR 0020. Hosted by `DotNetGE.Testing.Cases.Host` and `.Host.Wasm`, and by the generated MSTest adapter in `DotNetGE.Testing.Cases.Tests`.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json`; changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
