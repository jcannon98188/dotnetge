# DotNetGE.Rhi.Null.Host.Wasm

The Mono WASM host for the RHI Conformance Suite on the null Backend: the same `Program.cs` as `DotNetGE.Rhi.Null.Host`, published for `browser-wasm` and run under Node by `main.mjs` (which reuses the Smoke host's launcher).

- Role: the Mono WASM host of ADR 0020 and ADR 0027 (the "headless engine suites run on Mono WASM" rule of the Merge Gate).
- Ships: no, repo-only. Not in `DotNetGE.slnx`: the `cases` lane of `eng/Build` publishes it, so a plain build never needs the browser-wasm runtime pack.
- Run by hand: `dotnet publish tests/DotNetGE.Rhi.Null.Host.Wasm -c Release -o out`, then `node tests/DotNetGE.Rhi.Null.Host.Wasm/main.mjs out/wwwroot`.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Rhi`, `DotNetGE.Rhi.Null`
